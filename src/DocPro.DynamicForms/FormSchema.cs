using System.Text.RegularExpressions;

namespace DocPro.DynamicForms;

/// <summary>
/// Every field of one record's entry form — the host's built-in ones and the admin-defined ones of
/// the template version the record is pinned to — in the order they appear, with the rules that
/// apply to them.
/// <para>
/// This is the one description of "what this record's form is", and it exists so that the screen,
/// the save path and the publish gate stop each keeping their own. Before it there were two lists
/// and three copies of "which fields are required", and the copies had already drifted: the entry
/// screen checked the title, the publish gate did not.
/// </para>
/// <para>
/// A value, built per screen and thrown away. It is not cached and must not be: an admin who
/// republishes a template or reorders the built-in fields expects the next record to see it.
/// </para>
/// </summary>
public sealed class FormSchema
{
    /// <summary>
    /// How long an admin-supplied pattern gets to decide. The form is revalidated on every
    /// keystroke, so this is a budget rather than a safety net — a pattern that genuinely matches a
    /// field value returns in microseconds, and one that does not return is a rule nobody can use.
    /// </summary>
    private static readonly TimeSpan PatternTimeout = TimeSpan.FromMilliseconds(250);

    private readonly Dictionary<string, CustomFieldSpec> _customFieldsByKey;
    private readonly Dictionary<string, FieldSpec> _fieldsByKey;

    public FormSchema(int templateVersionId, IReadOnlyList<BuiltInFieldSpec> builtInFields, IReadOnlyList<CustomFieldSpec> customFields)
    {
        TemplateVersionId = templateVersionId;
        BuiltInFields = [.. builtInFields.OrderBy(f => f.DisplayOrder)];
        CustomFields = [.. customFields.OrderBy(f => f.DisplayOrder)];
        VisibleBuiltInFields = [.. BuiltInFields.Where(f => f.IsVisible)];
        AllFields = [.. BuiltInFields, .. CustomFields];
        _customFieldsByKey = CustomFields.ToDictionary(f => f.Key, StringComparer.Ordinal);
        // Built-in first, so a template that manages to define a field under a built-in key does
        // not shadow the host's own column. FieldKeyValidator is what stops that happening at all.
        _fieldsByKey = AllFields
            .GroupBy(f => f.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
    }

    /// <summary>The template version the record is pinned to (PLAN.md §5.1).</summary>
    public int TemplateVersionId { get; }

    public IReadOnlyList<BuiltInFieldSpec> BuiltInFields { get; }

    /// <summary>What the entry screen actually draws in its built-in grid.</summary>
    public IReadOnlyList<BuiltInFieldSpec> VisibleBuiltInFields { get; }

    public IReadOnlyList<CustomFieldSpec> CustomFields { get; }

    /// <summary>
    /// Built-in fields first, then admin-defined ones, each in display order — which is also the
    /// order they sit on the page, so a list of violations reads top to bottom.
    /// </summary>
    public IReadOnlyList<FieldSpec> AllFields { get; }

    /// <summary>
    /// The field a custom value belongs to, or null for a key this template version does not know.
    /// Orphaned keys are normal: a value written under an older template stays in the record
    /// untouched.
    /// </summary>
    public CustomFieldSpec? FindCustomField(string key) =>
        _customFieldsByKey.TryGetValue(key, out var field) ? field : null;

    /// <summary>
    /// Any field of this form by key, built-in or admin-defined — what a caller holding a
    /// <see cref="FieldViolation"/> needs to say which limit was broken.
    /// </summary>
    public FieldSpec? FindField(string key) =>
        _fieldsByKey.TryGetValue(key, out var field) ? field : null;

    /// <summary>
    /// The best name this engine has for a field. An admin-defined field carries its own label; a
    /// built-in one is named by the host's resources, which are none of this assembly's business,
    /// so its key is all there is. For a diagnostic message, not for the screen — a screen has the
    /// localiser and should use it.
    /// </summary>
    public string DescribeField(string key) => FindCustomField(key)?.Label ?? key;

    /// <summary>
    /// Everything wrong with a filled-in form, in the order the fields appear on it. The single
    /// statement of the rule: the entry screen calls it on every change to show the operator what
    /// is still missing, and the publish gate calls it to decide.
    /// </summary>
    public IReadOnlyList<FieldViolation> Validate(IFieldValueSource values)
    {
        var violations = new List<FieldViolation>();

        foreach (var field in AllFields)
        {
            if (!field.IsOffered)
            {
                continue;
            }

            if (!values.HasValue(field.Key))
            {
                if (field.IsRequired)
                {
                    violations.Add(new FieldViolation(field.Key, FieldViolationKind.Required));
                }

                // Nothing else can be wrong with a value that is not there. A blank optional field
                // failing a pattern is the classic way to make a form impossible to finish.
                continue;
            }

            AddRuleViolations(field, values.GetValue(field.Key), violations);
        }

        return violations;
    }

    /// <summary>
    /// The constraints the admin wrote, against a value that is present. Each applies to the shape
    /// it is about and stays silent otherwise: <c>maxLength</c> on a number or <c>minimum</c> on a
    /// piece of text is a rule that was written for the wrong field, and refusing every value of
    /// that field is not the way to report it.
    /// </summary>
    private static void AddRuleViolations(FieldSpec field, object? value, List<FieldViolation> violations)
    {
        var rules = field.Rules;

        if (value is string text)
        {
            if (rules.MaxLength is int maxLength && text.Length > maxLength)
            {
                violations.Add(new FieldViolation(field.Key, FieldViolationKind.TooLong));
            }

            if (rules.Pattern is string pattern && !MatchesPattern(text, pattern))
            {
                violations.Add(new FieldViolation(field.Key, FieldViolationKind.PatternMismatch));
            }
        }

        if (TryAsNumber(value, out var number))
        {
            if (rules.Minimum is decimal minimum && number < minimum)
            {
                violations.Add(new FieldViolation(field.Key, FieldViolationKind.BelowMinimum));
            }

            if (rules.Maximum is decimal maximum && number > maximum)
            {
                violations.Add(new FieldViolation(field.Key, FieldViolationKind.AboveMaximum));
            }
        }
    }

    /// <summary>
    /// A pattern that runs out of time is treated as no pattern, the same way
    /// <see cref="FieldRules.Parse"/> treats one that will not compile: the admin's text is
    /// untrusted input, and a rule nobody can evaluate must not be able to make every record of
    /// that field permanently unpublishable.
    /// </summary>
    private static bool MatchesPattern(string text, string pattern)
    {
        try
        {
            return Regex.IsMatch(text, pattern, RegexOptions.None, PatternTimeout);
        }
        catch (RegexMatchTimeoutException)
        {
            return true;
        }
    }

    /// <summary>
    /// Numbers reach here as <see cref="decimal"/> from an admin-defined field and as
    /// <see cref="int"/> from a built-in lookup column. Nothing else counts — a date, a checkbox
    /// and a number typed into a text box are not quantities <c>minimum</c> was written about, and
    /// a rule aimed at the wrong shape stays silent rather than guessing.
    /// </summary>
    private static bool TryAsNumber(object? value, out decimal number)
    {
        (var found, number) = value switch
        {
            decimal asDecimal => (true, asDecimal),
            int asInt => (true, asInt),
            long asLong => (true, asLong),
            double asDouble => (true, (decimal)asDouble),
            _ => (false, 0m),
        };

        return found;
    }
}
