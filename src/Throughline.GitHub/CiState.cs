using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Throughline.GitHub;

/// <summary>
/// The state of the work that CI computed, for a document opened from GitHub: the browser asks the state function
/// (Throughline.Auth, POST /api/state beside /api/token), which downloads the last artifact of the branch with the person's token.
/// </summary>
public static partial class CiState
{
    /// <summary>The state function beside the token function: …/api/token → …/api/state; "" without a token function.</summary>
    public static string Endpoint(string authUrl)
    {
        if (authUrl.Length == 0 || !Uri.TryCreate(authUrl, UriKind.Absolute, out var uri)) return "";
        var path = uri.AbsolutePath.TrimEnd('/');
        var slash = path.LastIndexOf('/');
        return new UriBuilder(uri) { Path = path[..(slash + 1)] + "state", Query = "" }.Uri.AbsoluteUri;
    }

    /// <summary>On the server: "owner/name" as GitHub writes it, and a branch that names something.</summary>
    public static bool IsValid(CiRequest? request) =>
        request is { Repository: { } repo, Branch: { Length: > 0 and <= 255 } branch }
        && RepositoryName().IsMatch(repo) && !branch.Contains("..", StringComparison.Ordinal) && !branch.Any(char.IsControl);

    /// <summary>In the browser: the last CI files of a branch, or what went wrong (null files and null error: CI of this branch left none).</summary>
    public static async Task<(CiFiles? Files, string? Error)> Request(HttpClient http, string endpoint, string token, string repository, string branch, CancellationToken cancel = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = JsonContent.Create(new CiRequest(repository, branch)) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        try
        {
            using var response = await http.SendAsync(request, cancel);
            if (!response.IsSuccessStatusCode)
            {
                CiError? error = null;
                try { error = await response.Content.ReadFromJsonAsync<CiError>(cancel); } catch (JsonException) { }
                // A bare 404: the branch has no CI files; a 404 with words: GitHub refused (no such repository, the app not installed).
                if (error is null && response.StatusCode == System.Net.HttpStatusCode.NotFound) return (null, null);
                return (null, error?.Error ?? $"сервер відповів {(int)response.StatusCode}");
            }
            return (await response.Content.ReadFromJsonAsync<CiFiles>(cancel), null);
        }
        catch (HttpRequestException) { return (null, "сервер недоступний"); }
        catch (JsonException) { return (null, "сервер відповів незрозуміло"); }
    }

    [GeneratedRegex(@"^[A-Za-z0-9-]+/[A-Za-z0-9._-]+$")]
    private static partial Regex RepositoryName();
}
