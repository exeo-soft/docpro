namespace DocPro.Data.Publishing;

/// <summary>
/// How far the files of already-published records have got (PLAN.md §7.2). Scoped to records that
/// exist in the target: a draft's files are legitimately un-ingested and would otherwise show up as
/// a backlog that nobody can clear.
/// </summary>
public sealed record MediaIngestSummary(int Ingested, int Pending, int Failed);
