using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Configuration;
using Microsoft.JSInterop;
using Throughline.GitHub;

namespace Throughline.Web;

/// <summary>
/// Sign-in through the GitHub App and the token for the API. Settings (wwwroot/appsettings.json, filled in when the site is published):
/// GitHub:ClientId — the app's client id, GitHub:AuthUrl — the token function (Throughline.Auth), GitHub:AppSlug — for the link to install the app.
/// The token lives in sessionStorage: it is gone when the tab is closed.
/// </summary>
public sealed class GitHubSession(HttpClient http, IJSRuntime js, IConfiguration config, NavigationManager nav)
{
    private const string TokenKey = "throughline.github", StateKey = "throughline.github.state";

    private sealed record Token(string Access, DateTimeOffset? Expires, string? Refresh);

    private Token? token;
    private bool restored;

    public string ClientId => config["GitHub:ClientId"]?.Trim() ?? "";

    /// <summary>The token function's address; one written without a scheme ("x.azurewebsites.net/api/token") is taken as https.</summary>
    public string AuthUrl => OAuth.Endpoint(config["GitHub:AuthUrl"]);
    public string? InstallUrl => config["GitHub:AppSlug"] is { Length: > 0 } slug ? $"https://github.com/apps/{slug}/installations/new" : null;

    /// <summary>The site was published with a GitHub App; without one the GitHub buttons are hidden.</summary>
    public bool Configured => ClientId.Length > 0 && AuthUrl.Length > 0;

    public bool SignedIn => token is not null;
    public GitHubUser? User { get; private set; }

    /// <summary>The token kept in this tab, if any.</summary>
    public async Task Restore()
    {
        if (restored) return;
        restored = true;
        var saved = await js.InvokeAsync<string?>("sessionStorage.getItem", TokenKey);
        if (saved is null) return;
        try { token = JsonSerializer.Deserialize<Token>(saved); }
        catch (JsonException) { token = null; }
    }

    /// <summary>Goes to GitHub; it comes back to this page with ?code=&amp;state=.</summary>
    public async Task SignIn()
    {
        var state = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        await js.InvokeVoidAsync("sessionStorage.setItem", StateKey, state);
        nav.NavigateTo(OAuth.AuthorizeUrl(ClientId, nav.BaseUri, state), forceLoad: true);
    }

    /// <summary>The page came back from GitHub: the code becomes a token. Null on success, else what went wrong.</summary>
    public async Task<string?> Complete(string code, string state)
    {
        var expected = await js.InvokeAsync<string?>("sessionStorage.getItem", StateKey);
        await js.InvokeVoidAsync("sessionStorage.removeItem", StateKey);
        if (expected is null || expected != state) return "Вхід не завершено: відповідь GitHub не відповідає запиту. Спробуйте ще раз.";
        var result = await Ask(code, null);
        return result is null ? null : $"GitHub не видав доступ: {result}.";
    }

    public async Task SignOut()
    {
        token = null;
        User = null;
        await js.InvokeVoidAsync("sessionStorage.removeItem", TokenKey);
    }

    /// <summary>The API with a fresh token: an expired one is renewed first. Throws when the person has to sign in again.</summary>
    public async Task<GitHubApi> Api() => new(http, await Access());

    /// <summary>
    /// The state of the work and the tests from the last CI run of a branch, through the state function beside the token function.
    /// Null files and null error: CI of this branch left none; not signed in — null and null too.
    /// </summary>
    public async Task<(CiFiles? Files, string? Error)> CiFiles(string repository, string branch)
    {
        await Restore();
        if (token is null || CiState.Endpoint(AuthUrl) is not { Length: > 0 } endpoint) return (null, null);
        string access;
        try { access = await Access(); }
        catch (GitHubException e) { return (null, e.Message); }
        return await CiState.Request(http, endpoint, access, repository, branch);
    }

    /// <summary>A fresh token: an expired one is renewed first.</summary>
    private async Task<string> Access()
    {
        await Restore();
        if (token is null) throw new GitHubException("Увійдіть через GitHub.");
        if (token.Expires is { } expires && expires < DateTimeOffset.UtcNow.AddMinutes(2))
        {
            if (token.Refresh is null || await Ask(null, token.Refresh) is not null)
            {
                await SignOut();
                throw new GitHubException("Вхід у GitHub застарів: увійдіть ще раз.");
            }
        }
        return token!.Access;
    }

    /// <summary>The signed-in person, asked once.</summary>
    public async Task<GitHubUser> Me() => User ??= await (await Api()).User();

    /// <summary>Asks the token function; null on success, else the error.</summary>
    private async Task<string?> Ask(string? code, string? refresh)
    {
        TokenResult result;
        try { result = await OAuth.Request(http, AuthUrl, code, refresh); }
        catch (HttpRequestException) { return "сервер входу недоступний (перевірте адресу функції й AllowedOrigins у ній)"; }
        catch (InvalidOperationException) { return "адреса сервера входу неправильна"; }
        catch (JsonException) { return "сервер входу відповів незрозуміло"; }
        if (result.AccessToken is null) return result.ErrorDescription ?? result.Error ?? "невідома помилка";
        token = new Token(result.AccessToken, result.ExpiresIn is { } s ? DateTimeOffset.UtcNow.AddSeconds(s) : null, result.RefreshToken);
        await js.InvokeVoidAsync("sessionStorage.setItem", TokenKey, JsonSerializer.Serialize(token));
        return null;
    }
}
