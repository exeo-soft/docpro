namespace DocPro.Data.Projects;

/// <summary>The numbers on a project's picker card (spec §5.6).</summary>
public sealed record ProjectStatistics(int DocumentCount, int DraftCount, int FailedSyncCount);
