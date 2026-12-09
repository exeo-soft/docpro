using DocPro.Data.Projects;

namespace DocPro.Web.Components.Layout;

internal sealed record LayoutProjectState(ProjectSummary Project, bool PublishingEnabled);
