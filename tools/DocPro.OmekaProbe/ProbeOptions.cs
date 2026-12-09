namespace DocPro.OmekaProbe;

/// <summary>
/// Credentials come from the command line or the environment. Environment wins when both are
/// present, because an argument is the one that ends up in shell history.
/// </summary>
internal sealed record ProbeOptions(string BaseUrl, string KeyIdentity, string KeyCredential, string OutputDirectory)
{
    public static ProbeOptions? Parse(string[] args, out string? error)
    {
        error = null;
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                error = $"Unexpected argument '{args[i]}'.";
                return null;
            }

            if (i + 1 >= args.Length)
            {
                error = $"Missing value for '{args[i]}'.";
                return null;
            }

            values[args[i][2..]] = args[++i];
        }

        var baseUrl = Environment.GetEnvironmentVariable("OMEKA_URL") ?? Get(values, "url");
        var keyIdentity = Environment.GetEnvironmentVariable("OMEKA_KEY_IDENTITY") ?? Get(values, "key-identity");
        var keyCredential = Environment.GetEnvironmentVariable("OMEKA_KEY_CREDENTIAL") ?? Get(values, "key-credential");
        var output = Get(values, "out") ?? "omeka-probe-out";

        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(keyIdentity) || string.IsNullOrWhiteSpace(keyCredential))
        {
            error = "A base URL, a key identity and a key credential are all required.";
            return null;
        }

        return new ProbeOptions(baseUrl.Trim(), keyIdentity.Trim(), keyCredential.Trim(), output);
    }

    private static string? Get(Dictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) ? value : null;
}
