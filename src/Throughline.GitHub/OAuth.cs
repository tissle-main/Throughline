using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Throughline.GitHub;

/// <summary>A token for the GitHub API; times in seconds from when it was issued, null when it does not expire.</summary>
public sealed record TokenResult(
    [property: JsonPropertyName("access_token")] string? AccessToken,
    [property: JsonPropertyName("expires_in")] int? ExpiresIn,
    [property: JsonPropertyName("refresh_token")] string? RefreshToken,
    [property: JsonPropertyName("refresh_token_expires_in")] int? RefreshTokenExpiresIn,
    [property: JsonPropertyName("error")] string? Error,
    [property: JsonPropertyName("error_description")] string? ErrorDescription);

/// <summary>
/// Sign-in through a GitHub App (the web flow): the browser goes to GitHub, comes back with a code, and the code becomes a token.
/// The exchange needs the app's secret, so it runs on a server (Throughline.Auth); the browser only builds the link and calls that server.
/// </summary>
public static class OAuth
{
    public const string TokenEndpoint = "https://github.com/login/oauth/access_token";

    /// <summary>The page on GitHub where the person allows the app; GitHub sends them back to <paramref name="redirectUri"/> with code and state.</summary>
    public static string AuthorizeUrl(string clientId, string redirectUri, string state) =>
        $"https://github.com/login/oauth/authorize?client_id={Uri.EscapeDataString(clientId)}&redirect_uri={Uri.EscapeDataString(redirectUri)}&state={Uri.EscapeDataString(state)}";

    /// <summary>On the server: a code from the sign-in, or a refresh token, becomes a token. Errors come back in <see cref="TokenResult.Error"/>.</summary>
    public static async Task<TokenResult> Exchange(HttpClient http, string clientId, string clientSecret, string? code, string? refreshToken, CancellationToken cancel = default)
    {
        var form = new Dictionary<string, string> { ["client_id"] = clientId, ["client_secret"] = clientSecret };
        if (refreshToken is not null) { form["grant_type"] = "refresh_token"; form["refresh_token"] = refreshToken; }
        else form["code"] = code ?? "";
        using var request = new HttpRequestMessage(HttpMethod.Post, TokenEndpoint) { Content = new FormUrlEncodedContent(form) };
        request.Headers.Accept.ParseAdd("application/json");
        using var response = await http.SendAsync(request, cancel);
        if (!response.IsSuccessStatusCode) return new TokenResult(null, null, null, null, "http_" + (int)response.StatusCode, null);
        return await response.Content.ReadFromJsonAsync<TokenResult>(cancel) ?? new TokenResult(null, null, null, null, "empty", null);
    }

    /// <summary>On the server: the page asking is one of the site's origins (a list separated by commas; exact match, a trailing slash ignored).</summary>
    public static bool IsAllowedOrigin(string? origin, string allowed) =>
        origin is not null && allowed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(a => string.Equals(a.TrimEnd('/'), origin, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The token function's address as written in the settings: trimmed, https when written without a scheme
    /// ("x.azurewebsites.net/api/token"); "" when it is not an http(s) address.
    /// </summary>
    public static string Endpoint(string? url)
    {
        var u = url?.Trim() ?? "";
        if (u.Length > 0 && !u.Contains("://", StringComparison.Ordinal)) u = "https://" + u.TrimStart('/');
        return Uri.TryCreate(u, UriKind.Absolute, out var parsed) && parsed.Scheme is "https" or "http" ? u : "";
    }

    /// <summary>In the browser: asks the token server (Throughline.Auth) to exchange a code or a refresh token.</summary>
    public static async Task<TokenResult> Request(HttpClient http, string authUrl, string? code, string? refreshToken, CancellationToken cancel = default)
    {
        using var response = await http.PostAsJsonAsync(authUrl, new TokenRequest(code, refreshToken), cancel);
        return await response.Content.ReadFromJsonAsync<TokenResult>(cancel) ?? new TokenResult(null, null, null, null, "empty", null);
    }
}

/// <summary>What the browser sends to the token server: a code from the sign-in, or a refresh token.</summary>
public sealed record TokenRequest(
    [property: JsonPropertyName("code")] string? Code,
    [property: JsonPropertyName("refresh_token")] string? RefreshToken);
