using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace SeamsApp.Tests;

/// <summary>
/// A single authenticated session against the test server. Wraps an <see cref="HttpClient"/>
/// and authenticates with the bearer access token issued by the real sign-in endpoint.
/// The client deliberately has no ambient cookie jar, so a request is authenticated only
/// by what the session explicitly sends; a sign-in that is meant to be observed through
/// the cookie scheme must opt in via <see cref="UseCookieAuthentication"/>.
/// Tests drive real HTTP through the real auth pipeline; no internals are touched.
/// </summary>
public class ApiSession
{
    private readonly HttpClient _client;
    private string? _authCookie;

    public ApiSession(HttpClient client)
    {
        _client = client;
    }

    public HttpClient Client => _client;

    /// <summary>The access token issued by the last successful sign-in, if any.</summary>
    public string? AccessToken { get; private set; }

    /// <summary>
    /// POSTs credentials to /api/auth/login and, on success, captures the issued bearer
    /// access token (and the cookie, for the dual-mode regression check) so subsequent
    /// requests authenticate. Returns the raw response so tests can also assert on
    /// failed logins.
    /// </summary>
    public async Task<HttpResponseMessage> LoginAsync(string email, string password)
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new { email, password });
        if (response.IsSuccessStatusCode)
        {
            // Snapshot the body once: reading it marks the one-shot stream consumed, so
            // replace it with a fresh copy for callers that assert on the response.
            var body = await response.Content.ReadAsStringAsync();
            response.Content = new StringContent(body, Encoding.UTF8, "application/json");

            _authCookie = ReadAuthCookie(response);
            AccessToken = ReadAccessToken(body);
            UseBearerAuthentication();
        }
        return response;
    }

    /// <summary>Authenticate subsequent requests with the access token (the default).</summary>
    public void UseBearerAuthentication()
    {
        _client.DefaultRequestHeaders.Remove("Cookie");
        _client.DefaultRequestHeaders.Authorization = AccessToken is null
            ? null
            : new AuthenticationHeaderValue("Bearer", AccessToken);
    }

    /// <summary>
    /// Authenticate subsequent requests with the sign-in cookie instead of the token.
    /// Used to prove cookie authentication still works while both schemes are alive.
    /// </summary>
    public void UseCookieAuthentication()
    {
        _client.DefaultRequestHeaders.Authorization = null;
        _client.DefaultRequestHeaders.Remove("Cookie");
        if (_authCookie is not null)
            _client.DefaultRequestHeaders.Add("Cookie", _authCookie);
    }

    public Task<HttpResponseMessage> GetAsync(string url) => _client.GetAsync(url);

    public Task<HttpResponseMessage> PostAsJsonAsync<T>(string url, T body) =>
        _client.PostAsJsonAsync(url, body);

    private static string? ReadAuthCookie(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var cookies)) return null;

        var auth = cookies.FirstOrDefault(c =>
            c.StartsWith("seams.auth=", StringComparison.OrdinalIgnoreCase));

        // Keep only the "seams.auth=value" pair; drop attributes (path, expiry, flags).
        return auth?.Split(';')[0];
    }

    private static string? ReadAccessToken(string body)
    {
        using var json = JsonDocument.Parse(body);
        return json.RootElement.TryGetProperty("accessToken", out var token) ? token.GetString() : null;
    }
}
