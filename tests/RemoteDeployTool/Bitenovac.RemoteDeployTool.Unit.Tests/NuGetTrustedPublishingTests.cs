using System.Net;
using System.Text;

namespace Bitenovac.RemoteDeployTool.Unit.Tests;

public sealed class NuGetTrustedPublishingTests
{
    private const string RequestUrl = "https://token.actions.test/request?api-version=2.0";

    [Fact]
    public async Task ExchangeAsync_ShouldReturnTheKey_WhenGitHubAndNuGetAnswer()
    {
        // Arrange
        var fake = new FakeExchange((HttpStatusCode.OK, "{\"value\":\"identity\"}"), (HttpStatusCode.OK, "{\"apiKey\":\"key\"}"));

        // Act
        var key = await NuGetTrustedPublishing.ExchangeAsync(new HttpClient(fake), RequestUrl, "request-token", "radivoje");

        // Assert
        Assert.Equal("key", key);
        Assert.Equal(
            [
                new SentRequest("GET", $"{RequestUrl}&audience=https%3A%2F%2Fwww.nuget.org", "Bearer request-token", string.Empty, "nuget/login-action"),
                new SentRequest("POST", "https://www.nuget.org/api/v2/token", "Bearer identity", "{\"username\":\"radivoje\",\"tokenType\":\"ApiKey\"}", "nuget/login-action"),
            ],
            fake.Requests);
    }

    [Fact]
    public async Task ExchangeAsync_ShouldFail_WhenGitHubRefusesTheRequest()
    {
        // Arrange
        var fake = new FakeExchange((HttpStatusCode.Unauthorized, "{}"));

        // Act
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => NuGetTrustedPublishing.ExchangeAsync(new HttpClient(fake), RequestUrl, "request-token", "radivoje"));

        // Assert
        Assert.Equal("GitHub refused the trusted publishing request (HTTP 401): {}", error.Message);
        Assert.Single(fake.Requests);
    }

    [Fact]
    public async Task ExchangeAsync_ShouldFail_WhenNuGetRefusesTheExchange()
    {
        // Arrange
        var fake = new FakeExchange((HttpStatusCode.OK, "{\"value\":\"identity\"}"), (HttpStatusCode.Forbidden, "{\"error\":\"no policy\"}"));

        // Act
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => NuGetTrustedPublishing.ExchangeAsync(new HttpClient(fake), RequestUrl, "request-token", "radivoje"));

        // Assert
        Assert.Equal("nuget.org refused the trusted publishing request (HTTP 403): {\"error\":\"no policy\"}", error.Message);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"value\":\"\"}")]
    [InlineData("null")]
    public async Task ExchangeAsync_ShouldFail_WhenGitHubDoesNotAnswerWithAnIdentity(string reply)
    {
        // Arrange
        var fake = new FakeExchange((HttpStatusCode.OK, reply));

        // Act
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => NuGetTrustedPublishing.ExchangeAsync(new HttpClient(fake), RequestUrl, "request-token", "radivoje"));

        // Assert
        Assert.Equal("GitHub did not answer with \"value\".", error.Message);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"apiKey\":\"\"}")]
    [InlineData("null")]
    public async Task ExchangeAsync_ShouldFail_WhenNuGetDoesNotAnswerWithAKey(string reply)
    {
        // Arrange
        var fake = new FakeExchange((HttpStatusCode.OK, "{\"value\":\"identity\"}"), (HttpStatusCode.OK, reply));

        // Act
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => NuGetTrustedPublishing.ExchangeAsync(new HttpClient(fake), RequestUrl, "request-token", "radivoje"));

        // Assert
        Assert.Equal("nuget.org did not answer with \"apiKey\".", error.Message);
    }

    [Fact]
    public async Task ExchangeAsync_ShouldShortenTheRefusal_WhenNuGetSendsALongReply()
    {
        // Arrange
        var reply = new string('x', 600);
        var fake = new FakeExchange((HttpStatusCode.OK, "{\"value\":\"identity\"}"), (HttpStatusCode.BadRequest, reply));

        // Act
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => NuGetTrustedPublishing.ExchangeAsync(new HttpClient(fake), RequestUrl, "request-token", "radivoje"));

        // Assert
        Assert.Equal($"nuget.org refused the trusted publishing request (HTTP 400): {new string('x', 500)}...", error.Message);
    }

    private sealed record SentRequest(string Method, string Url, string? Authorization, string Body, string? UserAgent);

    private sealed class FakeExchange(params (HttpStatusCode Status, string Body)[] replies) : HttpMessageHandler
    {
        private Queue<(HttpStatusCode Status, string Body)> Replies { get; } = new(replies);

        public List<SentRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new SentRequest(request.Method.Method, request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(), body, request.Headers.UserAgent.ToString()));

            var (status, content) = Replies.Dequeue();
            return new HttpResponseMessage(status) { Content = new StringContent(content, Encoding.UTF8, "application/json") };
        }
    }
}
