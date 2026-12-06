using System.Net;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using task2.Exceptions;
using task2.Services.Implementations;
using Xunit;

namespace task2.Tests;

public class NbuRateProviderTests
{
    private static readonly DateOnly Date = new(2026, 11, 27);
    private static readonly DateTimeOffset NoonUtc = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
        public List<Uri> Requests { get; } = new();
        public int CallCount => Requests.Count;

        public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(_respond(request));
        }
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _now;
        public FixedTimeProvider(DateTimeOffset now) => _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static string RateJson(string code, string rate) =>
        $$"""[{"r030":0,"txt":"x","rate":{{rate}},"cc":"{{code}}","exchangedate":"27.11.2026"}]""";

    private static FakeHandler HandlerWithRates(Dictionary<string, string> ratesByCode) =>
        new(req =>
        {
            var query = System.Web.HttpUtility.ParseQueryString(req.RequestUri!.Query);
            var code = query["valcode"]!;
            return ratesByCode.TryGetValue(code, out var rate) ? Json(RateJson(code, rate)) : Json("[]");
        });

    private static NbuRateProvider CreateProvider(
        FakeHandler handler, DateTimeOffset? now = null, IMemoryCache? cache = null) =>
        new(
            new HttpClient(handler) { BaseAddress = new Uri("https://nbu.test/NBUStatService/v1/statdirectory/") },
            cache ?? new MemoryCache(new MemoryCacheOptions()),
            new FixedTimeProvider(now ?? NoonUtc));

    [Fact]
    public async Task GetRate_ParsesNbuResponse_ForForeignCurrencyToUah()
    {
        var handler = HandlerWithRates(new() { ["EUR"] = "49.4942" });
        var provider = CreateProvider(handler);

        var rate = await provider.GetRateAsync("EUR", "UAH", Date);

        Assert.Equal(49.4942m, rate);
        var uri = Assert.Single(handler.Requests);
        Assert.Equal("/NBUStatService/v1/statdirectory/exchange", uri.AbsolutePath);
        Assert.Contains("valcode=EUR", uri.Query);
        Assert.Contains("date=20261127", uri.Query);
        Assert.Contains("json", uri.Query);
    }

    [Fact]
    public async Task GetRate_CrossRate_GoesThroughUah_AndIsRoundedToSixDecimals()
    {
        var handler = HandlerWithRates(new() { ["EUR"] = "49.4942", ["PLN"] = "11.5" });
        var provider = CreateProvider(handler);

        var rate = await provider.GetRateAsync("EUR", "PLN", Date);

        Assert.Equal(4.303843m, rate);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task GetRate_UahToForeign_UsesOneOverNbuRate_WithoutRequestingUah()
    {
        var handler = HandlerWithRates(new() { ["EUR"] = "49.4942" });
        var provider = CreateProvider(handler);

        var rate = await provider.GetRateAsync("UAH", "EUR", Date);

        Assert.Equal(0.020204m, rate);
        Assert.Equal(1, handler.CallCount);
        Assert.DoesNotContain("valcode=UAH", handler.Requests.Single().Query);
    }

    [Theory]
    [InlineData("UAH", "UAH")]
    [InlineData("EUR", "EUR")]
    [InlineData("eur", "EUR")]
    public async Task GetRate_SameCurrency_ReturnsOneWithoutCallingNbu(string from, string to)
    {
        var handler = HandlerWithRates(new());
        var provider = CreateProvider(handler);

        var rate = await provider.GetRateAsync(from, to, Date);

        Assert.Equal(1m, rate);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task GetRate_EmptyArray_ThrowsBadRequest_WithCurrencyAndDateInMessage()
    {
        var handler = HandlerWithRates(new());
        var provider = CreateProvider(handler);

        var ex = await Assert.ThrowsAsync<BadRequestException>(() => provider.GetRateAsync("EUR", "UAH", Date));

        Assert.Equal(400, ex.StatusCode);
        Assert.Contains("EUR", ex.Message);
        Assert.Contains("2026-11-27", ex.Message);
    }

    [Fact]
    public async Task GetRate_DefaultDate_ThrowsBadRequest_WithoutCallingNbu()
    {
        var handler = HandlerWithRates(new() { ["EUR"] = "49.4942" });
        var provider = CreateProvider(handler);

        await Assert.ThrowsAsync<BadRequestException>(() => provider.GetRateAsync("EUR", "UAH", default));

        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task GetRate_SecondCallForSameCurrencyAndDate_IsServedFromCache()
    {
        var handler = HandlerWithRates(new() { ["EUR"] = "49.4942" });
        var provider = CreateProvider(handler);

        var first = await provider.GetRateAsync("EUR", "UAH", Date);
        var second = await provider.GetRateAsync("EUR", "UAH", Date);

        Assert.Equal(first, second);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task GetRate_CacheIsKeyedByCurrency_SoEurIsRequestedOnceForDifferentPairs()
    {
        var handler = HandlerWithRates(new() { ["EUR"] = "49.4942", ["PLN"] = "11.5", ["USD"] = "42" });
        var provider = CreateProvider(handler);

        await provider.GetRateAsync("EUR", "PLN", Date);
        await provider.GetRateAsync("EUR", "USD", Date);

        Assert.Equal(3, handler.CallCount);
        Assert.Equal(1, handler.Requests.Count(u => u.Query.Contains("valcode=EUR")));
    }

    [Fact]
    public async Task GetRate_DifferentDates_AreCachedSeparately()
    {
        var handler = HandlerWithRates(new() { ["EUR"] = "49.4942" });
        var provider = CreateProvider(handler);

        await provider.GetRateAsync("EUR", "UAH", Date);
        await provider.GetRateAsync("EUR", "UAH", Date.AddDays(-1));

        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task GetRate_FutureDate_UsesTodayInKyiv_NotUtc()
    {
        // 27.11 22:30 UTC = 28.11 00:30 у Києві. За UTC "сьогодні" було б 27.11.
        var handler = HandlerWithRates(new() { ["EUR"] = "49.4942" });
        var provider = CreateProvider(handler, now: new DateTimeOffset(2026, 11, 27, 22, 30, 0, TimeSpan.Zero));

        await provider.GetRateAsync("EUR", "UAH", new DateOnly(2026, 12, 31));

        Assert.Contains("date=20261128", handler.Requests.Single().Query);
    }

    [Fact]
    public async Task GetRate_HttpErrorStatus_ThrowsServiceUnavailable_AndIsNotCached()
    {
        var healthy = false;
        var handler = new FakeHandler(_ => healthy
            ? Json(RateJson("EUR", "49.4942"))
            : new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var provider = CreateProvider(handler);

        var ex = await Assert.ThrowsAsync<ExternalServiceUnavailableException>(
            () => provider.GetRateAsync("EUR", "UAH", Date));
        Assert.Equal(503, ex.StatusCode);

        healthy = true;
        var rate = await provider.GetRateAsync("EUR", "UAH", Date);

        Assert.Equal(49.4942m, rate);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task GetRate_NetworkFailure_ThrowsServiceUnavailable()
    {
        var handler = new FakeHandler(_ => throw new HttpRequestException("no network"));
        var provider = CreateProvider(handler);

        await Assert.ThrowsAsync<ExternalServiceUnavailableException>(
            () => provider.GetRateAsync("EUR", "UAH", Date));
    }

    [Fact]
    public async Task GetRate_InvalidJson_ThrowsServiceUnavailable()
    {
        var handler = new FakeHandler(_ => Json("<html>Bad gateway</html>"));
        var provider = CreateProvider(handler);

        await Assert.ThrowsAsync<ExternalServiceUnavailableException>(
            () => provider.GetRateAsync("EUR", "UAH", Date));
    }
}