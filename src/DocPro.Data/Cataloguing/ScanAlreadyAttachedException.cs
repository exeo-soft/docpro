namespace DocPro.Data.Cataloguing;

/// <summary>
/// Thrown when <see cref="IDocumentService.AddFileAsync"/> loses the race to attach a scan: another
/// active record already claims <see cref="RelativePath"/> by the time the insert reaches the
/// database. The check the screen runs first
/// (<see cref="IDocumentService.FindDocumentIdsByFilePathsAsync"/>) is what catches this in the
/// common case; this is what catches it when two attach attempts land in the same instant and both
/// pass that check. The caller treats it exactly like "already used elsewhere" — see the attach loop
/// in <c>DocumentEntry.razor</c>.
/// </summary>
public sealed class ScanAlreadyAttachedException(string relativePath) : Exception(
    $"Το αρχείο '{relativePath}' χρησιμοποιείται ήδη από άλλη καταχώρηση.")
{
    public string RelativePath { get; } = relativePath;
}
