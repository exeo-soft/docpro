namespace DocPro.OmekaProbe;

internal sealed record Finding(Verdict Verdict, string Assumption, string Detail)
{
    public string Marker => Verdict switch
    {
        Verdict.Pass => "[ OK ]",
        Verdict.Fail => "[FAIL]",
        Verdict.Warn => "[WARN]",
        Verdict.Info => "[INFO]",
        _ => "[SKIP]",
    };
}
