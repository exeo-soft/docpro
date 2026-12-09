using System.Text.Json;
using DocPro.DynamicForms;

namespace DocPro.Data.Cataloguing;

/// <summary>
/// The admin-defined field values of one record, keyed by <c>FieldDefinition.Key</c>.
/// <para>
/// Owned by the record and meaningless away from it — there is no such thing as "the values with
/// id 7". It replaces the bare <c>IDictionary&lt;string, JsonElement&gt;</c> the record used to
/// expose, together with the static mapper that everyone had to remember to call: the rules for
/// what a stored value means, when it counts as filled in, and how it turns into something an
/// editor can bind to were spread over the entry screen, the publish gate and the publishing
/// snapshot, and every caller had to know which of the three shapes it was holding.
/// </para>
/// <para>
/// Mutable on purpose. The entry screen edits one record's values in place, keystroke by
/// keystroke, and a copy-on-write value would allocate a dictionary per keystroke to buy an
/// immutability nothing here needs. What is not negotiable is that the dictionary itself never
/// leaves: everything outside goes through <see cref="Set"/>.
/// </para>
/// <para>
/// Keys the current template version does not know are kept untouched rather than dropped — a
/// value catalogued under an older template stays with the record (PLAN.md §5.1).
/// </para>
/// </summary>
public sealed class CustomFieldValues
{
    private readonly Dictionary<string, JsonElement> _values;

    public CustomFieldValues() => _values = new(StringComparer.Ordinal);

    private CustomFieldValues(Dictionary<string, JsonElement> values) => _values = values;

    public int Count => _values.Count;

    /// <summary>
    /// The stored values as they sit in the column, for the few callers that genuinely want JSON.
    /// Read-only, and the elements are detached copies, so handing it out cannot corrupt the record.
    /// </summary>
    public IReadOnlyDictionary<string, JsonElement> Raw => _values;

    /// <summary>
    /// Elements are cloned one by one: an un-cloned <see cref="JsonElement"/> is a window onto the
    /// <c>JsonDocument</c> it was parsed from, and these outlive it.
    /// </summary>
    public static CustomFieldValues From(IEnumerable<KeyValuePair<string, JsonElement>> raw) =>
        new(raw.ToDictionary(pair => pair.Key, pair => pair.Value.Clone(), StringComparer.Ordinal));

    /// <summary>
    /// Reads the column. Deliberately not forgiving of malformed JSON the way
    /// <see cref="FieldRules.Parse"/> is: nobody hand-writes this one, so bad content here means a
    /// corrupted row, and silently opening it as an empty record would invite saving the emptiness
    /// back over it.
    /// </summary>
    public static CustomFieldValues Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new CustomFieldValues();
        }

        var parsed = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
        return parsed is null ? new CustomFieldValues() : new CustomFieldValues(new Dictionary<string, JsonElement>(parsed, StringComparer.Ordinal));
    }

    /// <summary>
    /// Writes the column. Default serializer options, which is what wrote every row already in the
    /// database — a different encoder would rewrite every record's escaping on its next save.
    /// </summary>
    public string ToJson() => JsonSerializer.Serialize(_values);

    public CustomFieldValues Clone() => From(_values);

    /// <summary>
    /// Compared as written rather than as a set of pairs, which makes reordering the same values
    /// count as a change. That is EF's dirty check, so the cost of the false positive is one UPDATE
    /// of a column that ends up identical — and the entry screen rewrites the whole object anyway.
    /// </summary>
    public bool ValueEquals(CustomFieldValues? other) =>
        other is not null && string.Equals(ToJson(), other.ToJson(), StringComparison.Ordinal);

    /// <summary>
    /// Whether <paramref name="key"/> holds anything — the single definition of "does this required
    /// field count as filled in". An empty string and an empty array are
    /// absent; <c>false</c> in a checkbox is an answer.
    /// </summary>
    public bool HasValue(string key)
    {
        return !_values.TryGetValue(key, out var value)
            ? false
            : value.ValueKind switch
        {
            JsonValueKind.Undefined or JsonValueKind.Null => false,
            JsonValueKind.String => !string.IsNullOrWhiteSpace(value.GetString()),
            JsonValueKind.Array => value.GetArrayLength() > 0,
            _ => true,
        };
    }

    /// <summary>
    /// The stored value as the CLR type the field's editor binds to, or null when the field is
    /// empty. The field is what says how to read the JSON — the same <c>"2026-01-01"</c> is a date
    /// or a piece of text depending on it.
    /// </summary>
    public object? GetValue(CustomFieldSpec field) =>
        _values.TryGetValue(field.Key, out var element) ? ConvertToFormValue(field.FieldType, element) : null;

    /// <summary>
    /// Everything the form has to render: the fields of the current template version, plus any
    /// orphaned key still carrying a value, which the form shows as read-only text.
    /// </summary>
    public IReadOnlyDictionary<string, object?> ToFormValues(IReadOnlyList<CustomFieldSpec> fields)
    {
        var typesByKey = fields.ToDictionary(f => f.Key, f => f.FieldType, StringComparer.Ordinal);
        var result = new Dictionary<string, object?>(_values.Count, StringComparer.Ordinal);

        foreach (var (key, element) in _values)
        {
            result[key] = typesByKey.TryGetValue(key, out var fieldType)
                ? ConvertToFormValue(fieldType, element)
                : ConvertOrphanedValue(element);
        }

        return result;
    }

    /// <summary>
    /// Stores what an editor produced. An empty value removes the key rather than storing a blank:
    /// the column is the record's own dictionary, and an absent key is how "not filled in" is
    /// spelled everywhere else.
    /// </summary>
    public void Set(CustomFieldSpec field, object? value)
    {
        if (IsEmptyValue(field.FieldType, value))
        {
            _values.Remove(field.Key);
            return;
        }

        _values[field.Key] = field.FieldType switch
        {
            FieldType.Number => JsonSerializer.SerializeToElement((decimal)value!),
            FieldType.Date => JsonSerializer.SerializeToElement((DateTime)value!),
            FieldType.Boolean => JsonSerializer.SerializeToElement((bool)value!),
            FieldType.MultiSelect => JsonSerializer.SerializeToElement((IEnumerable<string>)value!),
            _ => JsonSerializer.SerializeToElement((string)value!),
        };
    }

    private static object? ConvertToFormValue(FieldType fieldType, JsonElement element)
    {
        return element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
            ? null
            : fieldType switch
        {
            FieldType.Number => element.GetDecimal(),
            FieldType.Date => element.GetDateTime(),
            FieldType.Boolean => element.GetBoolean(),
            FieldType.MultiSelect => element.EnumerateArray().Select(e => e.GetString() ?? string.Empty).ToList(),
            _ => element.GetString(),
        };
    }

    private static string? ConvertOrphanedValue(JsonElement element) =>
        element.ValueKind == JsonValueKind.String ? element.GetString() : element.GetRawText();

    private static bool IsEmptyValue(FieldType fieldType, object? value) => fieldType switch
    {
        // false is a meaningful, deliberately-set value for a checkbox, not "empty".
        FieldType.Boolean => false,
        FieldType.MultiSelect => value is not IEnumerable<string> values || !values.Any(),
        _ => value switch
        {
            null => true,
            string text => string.IsNullOrWhiteSpace(text),
            _ => false,
        },
    };
}
