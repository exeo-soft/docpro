namespace DocPro.Data.Cataloguing;

/// <summary>A scan together with the project it belongs to — what <c>/files/{id}</c> needs to decide access.</summary>
public sealed record ProjectFile(DocumentFile File, int ProjectId);
