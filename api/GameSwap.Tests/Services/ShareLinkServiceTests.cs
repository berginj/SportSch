using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GameSwap.Functions.Services;
using GameSwap.Functions.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace GameSwap.Tests.Services;

public class ShareLinkServiceTests
{
    private const string LeagueId = "league-1";
    private const string Host = "sportsch.example.com";
    private const string CoachLink = "https://sportsch.example.com/?leagueId=league-1&teamId=TIGERS#coach-setup";

    private readonly Mock<IShortLinkProvider> _provider = new();
    private readonly Mock<IAuthorizationService> _authorization = new();

    private ShareLinkService CreateService(string role = Constants.Roles.LeagueAdmin)
    {
        _authorization.Setup(a => a.GetUserRoleAsync("admin", LeagueId)).ReturnsAsync(role);
        return new ShareLinkService(_provider.Object, _authorization.Object, new ConfigurationBuilder().Build());
    }

    [Fact]
    public async Task ShortensCoachSetupLinkThroughProvider()
    {
        _provider.SetupGet(p => p.IsConfigured).Returns(true);
        _provider.Setup(p => p.ShortenAsync(CoachLink, It.IsAny<CancellationToken>())).ReturnsAsync("https://bit.ly/tigers");

        var result = await CreateService().ShortenCoachSetupLinksAsync("admin", LeagueId, Host, new[] { CoachLink, CoachLink });

        Assert.True(result.Configured);
        var item = Assert.Single(result.Items);
        Assert.Equal(CoachLink, item.Url);
        Assert.Equal("https://bit.ly/tigers", item.ShortUrl);
        Assert.True(item.Shortened);
        _provider.Verify(p => p.ShortenAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("https://sportsch.example.com/?inviteId=secret-invite&leagueId=league-1#practice-signup")]
    [InlineData("https://sportsch.example.com/?leagueId=league-1&teamId=TIGERS&inviteId=secret#coach-setup")]
    [InlineData("https://sportsch.example.com/?leagueId=league-1&teamId=TIGERS&token=abc#coach-setup")]
    [InlineData("https://sportsch.example.com/?leagueId=other-league&teamId=TIGERS#coach-setup")]
    [InlineData("https://evil.example.com/?leagueId=league-1&teamId=TIGERS#coach-setup")]
    [InlineData("http://sportsch.example.com/?leagueId=league-1&teamId=TIGERS#coach-setup")]
    [InlineData("https://sportsch.example.com/api/teams?leagueId=league-1&teamId=TIGERS#coach-setup")]
    [InlineData("https://sportsch.example.com/?leagueId=league-1&teamId=TIGERS#calendar")]
    [InlineData("https://user:pw@sportsch.example.com/?leagueId=league-1&teamId=TIGERS#coach-setup")]
    public async Task RejectsNonShareableLinksWithoutCallingProvider(string url)
    {
        _provider.SetupGet(p => p.IsConfigured).Returns(true);

        var ex = await Assert.ThrowsAsync<ApiGuards.HttpError>(() =>
            CreateService().ShortenCoachSetupLinksAsync("admin", LeagueId, Host, new[] { CoachLink, url }));

        Assert.Equal(400, ex.Status);
        Assert.Equal(ErrorCodes.INVALID_INPUT, ex.Code);
        _provider.Verify(p => p.ShortenAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RequiresLeagueAdmin()
    {
        var ex = await Assert.ThrowsAsync<ApiGuards.HttpError>(() =>
            CreateService(Constants.Roles.Coach).ShortenCoachSetupLinksAsync("admin", LeagueId, Host, new[] { CoachLink }));

        Assert.Equal(403, ex.Status);
        Assert.Equal(ErrorCodes.FORBIDDEN, ex.Code);
    }

    [Fact]
    public async Task ReportsNotConfiguredWithoutShortening()
    {
        _provider.SetupGet(p => p.IsConfigured).Returns(false);

        var result = await CreateService().ShortenCoachSetupLinksAsync("admin", LeagueId, Host, new[] { CoachLink });

        Assert.False(result.Configured);
        var item = Assert.Single(result.Items);
        Assert.False(item.Shortened);
        Assert.Null(item.ShortUrl);
        Assert.Equal(ShareLinkService.ReasonNotConfigured, item.Reason);
        _provider.Verify(p => p.ShortenAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ProviderFailureFallsBackPerLink()
    {
        var other = CoachLink.Replace("TIGERS", "LIONS");
        _provider.SetupGet(p => p.IsConfigured).Returns(true);
        _provider.Setup(p => p.ShortenAsync(CoachLink, It.IsAny<CancellationToken>())).ReturnsAsync("https://bit.ly/tigers");
        _provider.Setup(p => p.ShortenAsync(other, It.IsAny<CancellationToken>())).ThrowsAsync(new ShortLinkException("down"));

        var result = await CreateService().ShortenCoachSetupLinksAsync("admin", LeagueId, Host, new[] { CoachLink, other });

        Assert.True(result.Items.Single(i => i.Url == CoachLink).Shortened);
        var failed = result.Items.Single(i => i.Url == other);
        Assert.False(failed.Shortened);
        Assert.Equal(ShareLinkService.ReasonUnavailable, failed.Reason);
    }

    [Fact]
    public async Task AllowsLocalDevLoopbackOriginOnDifferentPort()
    {
        const string local = "http://localhost:5173/?leagueId=league-1&teamId=TIGERS#coach-setup";
        _provider.SetupGet(p => p.IsConfigured).Returns(true);
        _provider.Setup(p => p.ShortenAsync(local, It.IsAny<CancellationToken>())).ReturnsAsync("https://bit.ly/local");

        var result = await CreateService().ShortenCoachSetupLinksAsync("admin", LeagueId, "localhost", new[] { local });

        Assert.True(Assert.Single(result.Items).Shortened);
    }
}

public class BitlyShortLinkProviderTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
        public List<(HttpRequestMessage Request, string Body)> Calls { get; } = new();

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Calls.Add((request, body));
            return _respond(request);
        }
    }

    private sealed class StubFactory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler;
        public StubFactory(HttpMessageHandler handler) => _handler = handler;
        public HttpClient CreateClient(string name) => new(_handler, disposeHandler: false);
    }

    private static BitlyShortLinkProvider CreateProvider(StubHandler handler, Dictionary<string, string?> settings) =>
        new(new StubFactory(handler), new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), NullLogger<BitlyShortLinkProvider>.Instance);

    [Fact]
    public async Task SendsConfiguredRequestAndCachesResult()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"link\":\"https://bit.ly/abc\",\"id\":\"bit.ly/abc\"}", Encoding.UTF8, "application/json")
        });
        var provider = CreateProvider(handler, new()
        {
            ["BITLY_ACCESS_TOKEN"] = "test-token",
            ["BITLY_GROUP_GUID"] = "Bg123",
        });

        var first = await provider.ShortenAsync("https://sportsch.example.com/?leagueId=l&teamId=t#coach-setup");
        var second = await provider.ShortenAsync("https://sportsch.example.com/?leagueId=l&teamId=t#coach-setup");

        Assert.Equal("https://bit.ly/abc", first);
        Assert.Equal(first, second);
        var call = Assert.Single(handler.Calls);
        Assert.Equal("https://api-ssl.bitly.com/v4/shorten", call.Request.RequestUri!.ToString());
        Assert.Equal("Bearer", call.Request.Headers.Authorization!.Scheme);
        Assert.Equal("test-token", call.Request.Headers.Authorization.Parameter);
        using var json = JsonDocument.Parse(call.Body);
        Assert.Equal("https://sportsch.example.com/?leagueId=l&teamId=t#coach-setup", json.RootElement.GetProperty("long_url").GetString());
        Assert.Equal("Bg123", json.RootElement.GetProperty("group_guid").GetString());
        Assert.False(json.RootElement.TryGetProperty("domain", out _));
    }

    [Fact]
    public async Task ThrowsShortLinkExceptionOnBitlyError()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        var provider = CreateProvider(handler, new() { ["BITLY_ACCESS_TOKEN"] = "test-token" });

        await Assert.ThrowsAsync<ShortLinkException>(() => provider.ShortenAsync("https://sportsch.example.com/?leagueId=l&teamId=t#coach-setup"));
    }

    [Fact]
    public void IsNotConfiguredWithoutToken()
    {
        var provider = CreateProvider(new StubHandler(_ => throw new InvalidOperationException()), new());
        Assert.False(provider.IsConfigured);
    }
}
