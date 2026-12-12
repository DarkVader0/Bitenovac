using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace Bitenovac.RemoteDeployTool;

/// <summary>
/// Exchanges the identity of a GitHub Actions run for a NuGet API key, so no key is stored anywhere.
/// </summary>
internal static class NuGetTrustedPublishing
{
    private const string Audience = "https://www.nuget.org";
    private const string TokenService = "https://www.nuget.org/api/v2/token";
    private const string UserAgent = "nuget/login-action";
    private const int MaximumDetail = 500;

    /// <summary>
    /// Exchanges the run's identity token for the API key that the user's trusted publishing policy grants.
    /// </summary>
    /// <param name="http">The client the requests are sent with.</param>
    /// <param name="requestUrl">The URL GitHub gives the run to request its identity token from.</param>
    /// <param name="requestToken">The bearer token that authorizes that request.</param>
    /// <param name="user">The NuGet user that created the policy.</param>
    /// <returns>The API key.</returns>
    /// <exception cref="InvalidOperationException">
    /// GitHub or nuget.org refused a request, or did not answer with the token or key it should.
    /// </exception>
    public static async Task<string> ExchangeAsync(HttpClient http, string requestUrl, string requestToken, string user)
    {
        var identityRequest = new HttpRequestMessage(HttpMethod.Get, $"{requestUrl}&audience={Uri.EscapeDataString(Audience)}");
        identityRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", requestToken);
        var identity = await Send(http, identityRequest, "value", "GitHub");

        var keyRequest = new HttpRequestMessage(HttpMethod.Post, TokenService)
        {
            Content = new StringContent(new JsonObject { ["username"] = user, ["tokenType"] = "ApiKey" }.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        keyRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", identity);
        return await Send(http, keyRequest, "apiKey", "nuget.org");
    }

    private static async Task<string> Send(HttpClient http, HttpRequestMessage request, string field, string service)
    {
        request.Headers.UserAgent.ParseAdd(UserAgent);
        using var response = await http.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"{service} refused the trusted publishing request (HTTP {(int)response.StatusCode}): {Shorten(body)}");

        var reply = JsonNode.Parse(body);
        return reply?[field]?.GetValue<string>() is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"{service} did not answer with \"{field}\".");
    }

    private static string Shorten(string body) => body.Length <= MaximumDetail ? body : body[..MaximumDetail] + "...";
}
