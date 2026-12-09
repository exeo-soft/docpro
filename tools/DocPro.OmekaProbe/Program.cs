using System.Globalization;
using System.Text;

using DocPro.OmekaProbe;
using DocPro.Publishing.OmekaS;

Console.OutputEncoding = Encoding.UTF8;

if (args.Contains("--help", StringComparer.OrdinalIgnoreCase) || args.Contains("-h", StringComparer.OrdinalIgnoreCase))
{
    PrintUsage();
    return 0;
}

var options = ProbeOptions.Parse(args, out var parseError);
if (options is null)
{
    Console.Error.WriteLine($"error: {parseError}");
    Console.Error.WriteLine();
    PrintUsage();
    return 2;
}

Console.WriteLine("DocPro Omeka S probe — READ ONLY");
Console.WriteLine("Every non-GET request is refused before it reaches the network (ReadOnlyGuardHandler).");
Console.WriteLine($"Target : {options.BaseUrl}");
Console.WriteLine($"Output : {Path.GetFullPath(options.OutputDirectory)}");
Console.WriteLine();

if (options.BaseUrl.TrimEnd('/').EndsWith("/api", StringComparison.OrdinalIgnoreCase))
{
    Console.WriteLine("warning: the URL ends in '/api'. OmekaApiClient appends 'api/' itself, so every");
    Console.WriteLine("         request will go to '/api/api/...'. Pass the site root instead.");
    Console.WriteLine();
}

// No resilience handler on purpose: in the app it is there to ride out blips (§11 pitfall 5),
// but here a retry would only hide the failure this tool exists to show.
using var guard = new ReadOnlyGuardHandler(new SocketsHttpHandler());
using var httpClient = new HttpClient(guard) { Timeout = TimeSpan.FromSeconds(30) };

var connection = new OmekaConnectionSettings(options.BaseUrl, options.KeyIdentity, options.KeyCredential);
var probes = new OmekaProbes(new OmekaApiClient(httpClient), connection, options.OutputDirectory);

using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(5));
var findings = await probes.RunAsync(cancellation.Token);

foreach (var finding in findings)
{
    Console.WriteLine($"{finding.Marker} {finding.Assumption}");
    Console.WriteLine($"       {finding.Detail}");
}

var failures = findings.Count(f => f.Verdict == Verdict.Fail);
var warnings = findings.Count(f => f.Verdict == Verdict.Warn);

Console.WriteLine();
Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
    $"{findings.Count(f => f.Verdict == Verdict.Pass)} confirmed, {failures} broken, {warnings} unproven, {findings.Count(f => f.Verdict == Verdict.Skip)} skipped."));
Console.WriteLine($"Raw JSON dumps: {Path.GetFullPath(options.OutputDirectory)}");

if (failures > 0)
    Console.WriteLine("At least one assumption in OmekaSPublishingTarget does not hold against this instance — see [FAIL] above.");

return failures > 0 ? 1 : 0;

static void PrintUsage()
{
    Console.WriteLine("""
        DocPro Omeka S probe — the read-only half of the PLAN.md §10 Phase 0 spike.

        Issues GET requests only. It cannot create, modify or delete anything: a
        DelegatingHandler throws on any other verb before the request is sent. Safe to
        point at a production instance.

        Usage:
          dotnet run --project tools/DocPro.OmekaProbe -- \
            --url https://omeka.example.gr \
            --key-identity <identity> \
            --key-credential <credential> \
            [--out omeka-probe-out]

        The URL is the site root, NOT the /api path.

        Credentials may also come from the environment, which keeps them out of shell
        history and is preferred:

          OMEKA_URL, OMEKA_KEY_IDENTITY, OMEKA_KEY_CREDENTIAL

        What it checks:
          - the instance answers, and the key pair is accepted (levels 1 and 2 of §6.3;
            level 3 is skipped because it writes)
          - per_page=100 is honoured, so ListPropertiesAsync's short-page break does not
            silently truncate the mapping dropdown
          - every property resolves to a term, via o:term or the prefix fallback
          - ?term=dcterms:title really filters, rather than being ignored and handing back
            the wrong property id
          - the live shape of custom vocabs, resource templates, items, item sets and media
          - the payload BuildDryRunPreviewAsync generates from real property ids
        """);
}
