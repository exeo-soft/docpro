using MudBlazor;

namespace DocPro.Web.Theming;

/// <summary>
/// The colour vocabulary of the gov.gr design system mapped onto MudBlazor's theme tokens.
/// The same values exist as CSS custom properties in <c>wwwroot/css/govgr.css</c>.
/// </summary>
public static class GovGrTheme
{
    /// <summary>The primary gov.gr blue.</summary>
    public const string PrimaryBlue = "#003375";

    public const string LinkBlue = "#1a4fa0";
    public const string Success = "#1d7a3e";
    public const string Warning = "#b35c00";
    public const string Error = "#a4201f";
    public const string Border = "#b1b4b6";
    public const string Surface = "#f3f2f1";

    private static readonly string[] SystemSansFont =
        ["-apple-system", "BlinkMacSystemFont", "Segoe UI", "Helvetica Neue", "Helvetica", "Arial", "sans-serif"];

    public static MudTheme MudTheme { get; } = new()
    {
        PaletteLight = new PaletteLight
        {
            Primary = PrimaryBlue,
            PrimaryDarken = "#002455",
            Secondary = LinkBlue,
            Success = Success,
            Warning = Warning,
            Error = Error,
            Surface = "#ffffff",
            Background = "#ffffff",
            BackgroundGray = Surface,
            LinesDefault = Border,
            TableLines = Border,
            TextPrimary = "#0b0c0c",
            TextSecondary = "#505a5f",
        },
        Typography = new Typography
        {
            Default = new DefaultTypography
            {
                FontFamily = SystemSansFont,
            },
        },
        LayoutProperties = new LayoutProperties
        {
            DefaultBorderRadius = "4px",
        },
    };
}
