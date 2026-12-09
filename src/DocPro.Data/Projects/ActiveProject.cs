namespace DocPro.Data.Projects;

/// <summary>A project a background worker visits on this tick.</summary>
public sealed record ActiveProject(int Id, string Slug);
