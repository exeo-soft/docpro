using DocPro.Publishing;
using DocPro.Storage;

namespace DocPro.Data.Publishing;

internal sealed class MediaIngestBatch(
    IDocumentStorage? storage,
    IReadOnlyList<DocumentMediaSnapshot> media,
    IReadOnlyList<MediaIngestItemResult> unresolvable) : IMediaIngestBatch
{
    public static IMediaIngestBatch Empty() => new MediaIngestBatch(storage: null, [], []);

    public IReadOnlyList<DocumentMediaSnapshot> Media => media;

    public IReadOnlyList<MediaIngestItemResult> Unresolvable => unresolvable;

    public ValueTask DisposeAsync() => storage?.DisposeAsync() ?? ValueTask.CompletedTask;
}
