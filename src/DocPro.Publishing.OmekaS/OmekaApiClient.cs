using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace DocPro.Publishing.OmekaS;

/// <summary>
/// Thin typed wrapper around <see cref="HttpClient"/> for the Omeka S REST API.
/// <c>key_identity</c>/<c>key_credential</c> are query-string parameters, not headers (confirmed
/// against Omeka's own developer docs). Resilience is configured on the <see cref="HttpClient"/>
/// registration (<see cref="OmekaResilience.AddOmekaResilienceHandler"/>, PLAN.md §11 pitfall 5), not here.
/// </summary>
public sealed class OmekaApiClient(HttpClient httpClient)
{
    public Task<HttpResponseMessage> GetAsync(OmekaConnectionSettings connection, string path, CancellationToken cancellationToken = default) =>
        httpClient.GetAsync(BuildUri(connection, path), cancellationToken);

    public Task<HttpResponseMessage> PostAsync(OmekaConnectionSettings connection, string path, object body, CancellationToken cancellationToken = default) =>
        httpClient.PostAsJsonAsync(BuildUri(connection, path), body, cancellationToken);

    public Task<HttpResponseMessage> PutAsync(OmekaConnectionSettings connection, string path, object body, CancellationToken cancellationToken = default) =>
        httpClient.PutAsJsonAsync(BuildUri(connection, path), body, cancellationToken);

    /// <summary>
    /// For the file URLs a media resource carries (<c>o:original_url</c>, <c>o:thumbnail_urls</c>).
    /// Those are served by the web server, not the API, so the key goes nowhere near them — it would
    /// only end up in an access log, or with whatever host the files are offloaded to.
    /// </summary>
    public Task<HttpResponseMessage> GetFileAsync(Uri fileUri, CancellationToken cancellationToken = default) =>
        httpClient.GetAsync(fileUri, cancellationToken);

    public Task<HttpResponseMessage> DeleteAsync(OmekaConnectionSettings connection, string path, CancellationToken cancellationToken = default) =>
        httpClient.DeleteAsync(BuildUri(connection, path), cancellationToken);

    /// <summary>
    /// The file-upload shape Omeka's API expects (PLAN.md §7.2): the JSON in a form field called
    /// <c>data</c>, the bytes in <c>file[0]</c>. One file per request — the ingesters upload
    /// page by page so a single failure stays a single failure, so there is never a
    /// <c>file[1]</c> to send.
    /// </summary>
    public async Task<HttpResponseMessage> PostMultipartAsync(
        OmekaConnectionSettings connection,
        string path,
        object data,
        Stream file,
        string fileName,
        string mimeType,
        CancellationToken cancellationToken = default)
    {
        using var content = new MultipartFormDataContent();

        // Quoted explicitly: .NET leaves a name that needs no quoting bare, and this wire format is
        // being read by PHP on the other end, not by another .NET client.
        var dataContent = new StringContent(JsonSerializer.Serialize(data));
        dataContent.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data") { Name = "\"data\"" };
        content.Add(dataContent);

        var fileContent = new StreamContent(file);
        if (MediaTypeHeaderValue.TryParse(mimeType, out var parsedMimeType))
            fileContent.Headers.ContentType = parsedMimeType;
        content.Add(fileContent, "file[0]", fileName);

        return await httpClient.PostAsync(BuildUri(connection, path), content, cancellationToken);
    }

    private static Uri BuildUri(OmekaConnectionSettings connection, string path)
    {
        var baseUri = new Uri(connection.BaseUrl.TrimEnd('/') + "/", UriKind.Absolute);
        var relativePath = path.TrimStart('/');
        var separator = relativePath.Contains('?') ? "&" : "?";
        var keyIdentity = Uri.EscapeDataString(connection.KeyIdentity);
        var keyCredential = Uri.EscapeDataString(connection.KeyCredential);
        return new Uri(baseUri, $"{relativePath}{separator}key_identity={keyIdentity}&key_credential={keyCredential}");
    }
}
