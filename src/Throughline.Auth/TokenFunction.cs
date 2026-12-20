using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Throughline.GitHub;

namespace Throughline.Auth;

/// <summary>
/// POST /api/token {"code": "..."} or {"refresh_token": "..."} → the token from GitHub, as GitHub gives it.
/// Answers only the site's origins (AllowedOrigins, separated by commas); the secret never leaves the server.
/// </summary>
public sealed class TokenFunction
{
    private static readonly HttpClient Http = new();

    [Function("token")]
    public async Task<HttpResponseData> Run([HttpTrigger(AuthorizationLevel.Anonymous, "post", "options")] HttpRequestData request)
    {
        var origin = request.Headers.TryGetValues("Origin", out var o) ? o.FirstOrDefault() : null;
        if (!OAuth.IsAllowedOrigin(origin, Setting("AllowedOrigins"))) return Plain(request, HttpStatusCode.Forbidden, null);
        if (request.Method == "OPTIONS") return Plain(request, HttpStatusCode.NoContent, origin);

        TokenRequest? asked;
        try { asked = await JsonSerializer.DeserializeAsync<TokenRequest>(request.Body); }
        catch (JsonException) { asked = null; }
        if (asked is null || string.IsNullOrWhiteSpace(asked.Code) == string.IsNullOrWhiteSpace(asked.RefreshToken))
            return await Json(request, HttpStatusCode.BadRequest, origin, new TokenResult(null, null, null, null, "bad_request", "Потрібен code або refresh_token."));

        var token = await OAuth.Exchange(Http, Setting("GitHubClientId"), Setting("GitHubClientSecret"), asked.Code, asked.RefreshToken);
        return await Json(request, token.AccessToken is null ? HttpStatusCode.BadRequest : HttpStatusCode.OK, origin, token);
    }

    private static string Setting(string name) => Environment.GetEnvironmentVariable(name) ?? "";

    private static HttpResponseData Plain(HttpRequestData request, HttpStatusCode status, string? origin)
    {
        var response = request.CreateResponse(status);
        if (origin is not null)
        {
            response.Headers.Add("Access-Control-Allow-Origin", origin);
            response.Headers.Add("Access-Control-Allow-Methods", "POST, OPTIONS");
            response.Headers.Add("Access-Control-Allow-Headers", "Content-Type");
            response.Headers.Add("Vary", "Origin");
        }
        response.Headers.Add("Cache-Control", "no-store");
        return response;
    }

    private static async Task<HttpResponseData> Json(HttpRequestData request, HttpStatusCode status, string? origin, TokenResult body)
    {
        var response = Plain(request, status, origin);
        response.Headers.Add("Content-Type", "application/json");
        await response.WriteStringAsync(JsonSerializer.Serialize(body));
        return response;
    }
}
