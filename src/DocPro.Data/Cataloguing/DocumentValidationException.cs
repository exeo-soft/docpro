using DocPro.DynamicForms;

namespace DocPro.Data.Cataloguing;

/// <summary>
/// Thrown when a record is asked to do something its own state forbids — today only
/// <see cref="Document.Publish"/>, which needs every required field answered and every answer
/// within the limits its field was given (PLAN.md §5.3).
/// <para>
/// The <see cref="Violations"/> are the point; the message is a fallback for whoever catches this
/// without looking. A screen has the localised labels and the anchors to jump to, so it should
/// render the list itself rather than show the sentence.
/// </para>
/// </summary>
public sealed class DocumentValidationException : Exception
{
    public DocumentValidationException()
        : this([])
    {
    }

    public DocumentValidationException(string message)
        : base(message) => Violations = [];

    public DocumentValidationException(string message, Exception innerException)
        : base(message, innerException) => Violations = [];

    public DocumentValidationException(IReadOnlyList<FieldViolation> violations, FormSchema? schema = null)
        : base(BuildMessage(violations, schema)) => Violations = violations;

    public IReadOnlyList<FieldViolation> Violations { get; }

    private static string BuildMessage(IReadOnlyList<FieldViolation> violations, FormSchema? schema)
    {
        if (violations.Count == 0)
        {
            return "Η καταχώρηση δεν πέρασε τον έλεγχο.";
        }

        // Distinct: one field can break two rules at once — too long and not matching its pattern —
        // and naming it twice says nothing the first mention did not.
        var names = violations
            .Select(v => schema?.DescribeField(v.FieldKey) ?? v.FieldKey)
            .Distinct(StringComparer.Ordinal);

        return $"Η καταχώρηση δεν μπορεί να δημοσιευτεί. Ελέγξτε τα πεδία: {string.Join(", ", names)}.";
    }
}
