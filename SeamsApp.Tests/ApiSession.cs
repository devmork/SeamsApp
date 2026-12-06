using System.Net.Http.Json;

namespace SeamsApp.Tests;

/// <summary>
/// A single authenticated session against the test server. Wraps an <see cref="HttpClient"/>
/// and manages the <c>seams.auth</c> cookie explicitly, because the TestServer client handler
/// does not persist cookies on its own. Tests drive real HTTP through the real cookie and
/// antiforgery pipeline; no internals are touched.
/// </summary>
public class ApiSession
{
    private readonly HttpClient _client;

    public ApiSession(HttpClient client)
    {
        _client = client;
    }

    public HttpClient Client => _client;

    /// <summary>
    /// POSTs credentials to /api/auth/login and, on success, captures the auth cookie so
    /// subsequent requests on this session are authenticated. Returns the raw response so
    /// tests can also assert on failed logins.
    /// </summary>
    public async Task<HttpResponseMessage> LoginAsync(string email, string password)
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new { email, password });
        if (response.IsSuccessStatusCode)
        {
            CaptureAuthCookie(response);
        }
        return response;
    }

    public Task<HttpResponseMessage> GetAsync(string url) => _client.GetAsync(url);

    public Task<HttpResponseMessage> PostAsJsonAsync<T>(string url, T body) =>
        _client.PostAsJsonAsync(url, body);

    private void CaptureAuthCookie(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var cookies)) return;

        var auth = cookies.FirstOrDefault(c =>
            c.StartsWith("seams.auth=", StringComparison.OrdinalIgnoreCase));
        if (auth is null) return;

        // Keep only the "seams.auth=value" pair; drop attributes (path, expiry, flags).
        var cookiePair = auth.Split(';')[0];
        _client.DefaultRequestHeaders.Remove("Cookie");
        _client.DefaultRequestHeaders.Add("Cookie", cookiePair);
    }
}
