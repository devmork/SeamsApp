using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace SeamsApp.Tests;

/// <summary>
/// A single authenticated session against the test server. Wraps an <see cref="HttpClient"/>
/// and authenticates only with the bearer access token issued by the real sign-in
/// endpoint. The client deliberately has no ambient cookie jar, and sign-in issues
/// no cookie at all (bearer access token plus refresh token in the body), so a
/// request is authenticated only by the bearer token this session explicitly sends.
/// Tests drive real HTTP through the real auth pipeline; no internals are touched.
/// </summary>
public class ApiSession
{
    private readonly HttpClient _client;

    public ApiSession(HttpClient client)
    {
        _client = client;
    }

    public HttpClient Client => _client;

    /// <summary>The access token issued by the last successful sign-in, if any.</summary>
    public string? AccessToken { get; private set; }

    /// <summary>The refresh token issued by the last successful sign-in, if any.</summary>
    public string? RefreshToken { get; private set; }

    /// <summary>
    /// POSTs credentials to /api/auth/login and, on success, captures the issued
    /// bearer access token so subsequent requests authenticate. Returns the raw
    /// response so tests can also assert on failed logins.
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

            AccessToken = ReadProperty(body, "accessToken");
            RefreshToken = ReadProperty(body, "refreshToken");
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

    public Task<HttpResponseMessage> GetAsync(string url) => _client.GetAsync(url);

    public Task<HttpResponseMessage> PostAsJsonAsync<T>(string url, T body) =>
        _client.PostAsJsonAsync(url, body);

    private static string? ReadProperty(string body, string name)
    {
        using var json = JsonDocument.Parse(body);
        return json.RootElement.TryGetProperty(name, out var value) ? value.GetString() : null;
    }
}
