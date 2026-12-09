namespace DocPro.DynamicForms;

public static class FieldTypeTranslator
{
    public record FieldTypeItem(FieldType Value, string Text);

    public static ICollection<FieldTypeItem> GetTypes()
        => [..Enum.GetValues<FieldType>().Select(v => new FieldTypeItem(v, Translate(v)))];

    private static string Translate(FieldType type) =>
         type switch
        {
            FieldType.Text => "Πεδίο κειμένου",
            FieldType.MultilineText => "Πεδίο κειμένου πολλών γραμμών",
            FieldType.Number => "Αριθμητικό πεδίο",
            FieldType.Date => "Πεδίο Ημερομηνίας",
            FieldType.Boolean => "Πεδίο Αληθές/Ψευδές",
            FieldType.SingleSelect => "Πεδίο επιλογής",
            FieldType.MultiSelect => "Πεδίο πολλαπλής επιλογής",
            FieldType.Files => "Πεδίο επιλιογής Αρχείων",
            _ => string.Empty,
        };
}