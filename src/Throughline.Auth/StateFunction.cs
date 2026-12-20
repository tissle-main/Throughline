using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Throughline.GitHub;

namespace Throughline.Auth;

/// <summary>
/// POST /api/state {"repository": "o/r", "branch": "main"} with the person's GitHub token (Authorization: Bearer) →
/// the files of the last CI artifact of the branch (the state of the work and the tests), or 404 when there is none.
/// The archive lies in storage that does not answer the site's page, so it is read here; the token only passes through
/// to GitHub, which decides what the person may read. Answers only AllowedOrigins, like the token function.
/// </summary>
public sealed class StateFunction
{
    private static readonly HttpClient Http = new();

    [Function("state")]
    public async Task<HttpResponseData> Run([HttpTrigger(AuthorizationLevel.Anonymous, "post")] HttpRequestData request)
    {
        var origin = request.Headers.TryGetValues("Origin", out var o) ? o.FirstOrDefault() : null;
        if (!OAuth.IsAllowedOrigin(origin, Environment.GetEnvironmentVariable("AllowedOrigins") ?? "")) return Plain(request, HttpStatusCode.Forbidden);

        var auth = request.Headers.TryGetValues("Authorization", out var a) ? a.FirstOrDefault() : null;
        if (auth is null || !auth.StartsWith("Bearer ", StringComparison.Ordinal) || auth.Length <= 7)
            return await Json(request, HttpStatusCode.Unauthorized, new CiError("Увійдіть через GitHub."));

        CiRequest? asked;
        try { asked = await JsonSerializer.DeserializeAsync<CiRequest>(request.Body); }
        catch (JsonException) { asked = null; }
        if (!CiState.IsValid(asked)) return await Json(request, HttpStatusCode.BadRequest, new CiError("Потрібні repository (власник/назва) і branch."));

        try
        {
            var files = await new GitHubApi(Http, auth[7..]).CiFiles(asked!.Repository!, asked.Branch!);
            return files is null ? Plain(request, HttpStatusCode.NotFound) : await Json(request, HttpStatusCode.OK, files);
        }
        catch (GitHubException e)
        {
            return await Json(request, e.Status is >= 400 and < 500 ? (HttpStatusCode)e.Status : HttpStatusCode.BadGateway, new CiError(e.Message));
        }
        catch (HttpRequestException)
        {
            return await Json(request, HttpStatusCode.BadGateway, new CiError("GitHub недоступний."));
        }
    }

    private static HttpResponseData Plain(HttpRequestData request, HttpStatusCode status)
    {
        var response = request.CreateResponse(status);
        response.Headers.Add("Cache-Control", "no-store");
        return response;
    }

    private static async Task<HttpResponseData> Json<T>(HttpRequestData request, HttpStatusCode status, T body)
    {
        var response = Plain(request, status);
        response.Headers.Add("Content-Type", "application/json");
        await response.WriteStringAsync(JsonSerializer.Serialize(body));
        return response;
    }
}
