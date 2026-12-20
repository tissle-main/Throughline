using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Throughline.GitHub;

namespace Throughline.Auth;

/// <summary>
/// POST /api/token {"code": "..."} or {"refresh_token": "..."} → the token from GitHub, as GitHub gives it.
/// Answers only the site's origins (AllowedOrigins, separated by commas); the secret never leaves the server.
/// CORS headers come from the Functions host (its CORS setting in the portal, Host.CORS in local.settings.json):
/// the host answers the preflight itself, and headers added here as well would be sent twice.
/// </summary>
public sealed class TokenFunction
{
    private static readonly HttpClient Http = new();

    [Function("token")]
    public async Task<HttpResponseData> Run([HttpTrigger(AuthorizationLevel.Anonymous, "post")] HttpRequestData request)
    {
        var origin = request.Headers.TryGetValues("Origin", out var o) ? o.FirstOrDefault() : null;
        if (!OAuth.IsAllowedOrigin(origin, Setting("AllowedOrigins"))) return Plain(request, HttpStatusCode.Forbidden);

        TokenRequest? asked;
        try { asked = await JsonSerializer.DeserializeAsync<TokenRequest>(request.Body); }
        catch (JsonException) { asked = null; }
        if (asked is null || string.IsNullOrWhiteSpace(asked.Code) == string.IsNullOrWhiteSpace(asked.RefreshToken))
            return await Json(request, HttpStatusCode.BadRequest, new TokenResult(null, null, null, null, "bad_request", "Потрібен code або refresh_token."));

        var token = await OAuth.Exchange(Http, Setting("GitHubClientId"), Setting("GitHubClientSecret"), asked.Code, asked.RefreshToken);
        return await Json(request, token.AccessToken is null ? HttpStatusCode.BadRequest : HttpStatusCode.OK, token);
    }

    private static string Setting(string name) => Environment.GetEnvironmentVariable(name) ?? "";

    private static HttpResponseData Plain(HttpRequestData request, HttpStatusCode status)
    {
        var response = request.CreateResponse(status);
        response.Headers.Add("Cache-Control", "no-store");
        return response;
    }

    private static async Task<HttpResponseData> Json(HttpRequestData request, HttpStatusCode status, TokenResult body)
    {
        var response = Plain(request, status);
        response.Headers.Add("Content-Type", "application/json");
        await response.WriteStringAsync(JsonSerializer.Serialize(body));
        return response;
    }
}
