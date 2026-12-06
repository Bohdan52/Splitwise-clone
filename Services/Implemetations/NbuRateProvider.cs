using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Polly;
using task2.Domain;
using task2.Exceptions;
using task2.Services.Interfaces;

namespace task2.Services.Implementations;

public sealed class NbuRateProvider : ICurrencyRateProvider
{
    private static readonly TimeSpan PastDateCacheTtl = TimeSpan.FromDays(7);
    private static readonly TimeSpan TodayCacheTtl = TimeSpan.FromHours(1);

    private readonly HttpClient _http;
    private readonly IMemoryCache _cache;
    private readonly TimeProvider _time;

    public NbuRateProvider(HttpClient http, IMemoryCache cache, TimeProvider time)
    {
        _http = http;
        _cache = cache;
        _time = time;
    }

    public async Task<decimal> GetRateAsync(
        string fromCurrency, string toCurrency, DateOnly date, CancellationToken cancellationToken = default)
    {
        var from = CurrencyCode.Normalize(fromCurrency);
        var to = CurrencyCode.Normalize(toCurrency);

        if (from == to) return 1m;

        if (date == default)
            throw new BadRequestException("Дата витрати не вказана.");

        var effectiveDate = ClampToToday(date);

        var fromUah = await GetUahPerUnitAsync(from, effectiveDate, cancellationToken);
        var toUah = await GetUahPerUnitAsync(to, effectiveDate, cancellationToken);

        return Math.Round(fromUah / toUah, 6, MidpointRounding.AwayFromZero);
    }

    private async Task<decimal> GetUahPerUnitAsync(string currency, DateOnly date, CancellationToken ct)
    {
        if (currency == CurrencyCode.Uah) return 1m; 
        var key = $"nbu-rate:{currency}:{date:yyyyMMdd}";

        return await _cache.GetOrCreateAsync(key, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = date < Today() ? PastDateCacheTtl : TodayCacheTtl;
            return await FetchUahPerUnitAsync(currency, date, ct);
        });
    }

    private async Task<decimal> FetchUahPerUnitAsync(string currency, DateOnly date, CancellationToken ct)
    {
        var url = $"exchange?valcode={Uri.EscapeDataString(currency)}" +
                  $"&date={date.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}&json";

        List<NbuRateItem>? items;
        try
        {
            using var response = await _http.GetAsync(url, ct);
            response.EnsureSuccessStatusCode();
            items = await response.Content.ReadFromJsonAsync<List<NbuRateItem>>(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
                                   ex is HttpRequestException or TaskCanceledException
                                      or JsonException or ExecutionRejectedException)
        {
            throw new ExternalServiceUnavailableException(
                "Сервіс курсів валют НБУ тимчасово недоступний. Спробуйте пізніше.");
        }

        var item = items?.FirstOrDefault(i =>
            string.Equals(i.Cc, currency, StringComparison.OrdinalIgnoreCase) && i.Rate > 0);

        if (item is null)
            throw new BadRequestException(
                $"Не знайдено курс НБУ для валюти {currency} на {date:yyyy-MM-dd}.");

        return item.Rate;
    }
    private DateOnly ClampToToday(DateOnly date)
    {
        var today = Today();
        return date > today ? today : date;
    }

    private DateOnly Today()
    {
        var kyivNow = TimeZoneInfo.ConvertTime(_time.GetUtcNow(), KyivTimeZone.Value);
        return DateOnly.FromDateTime(kyivNow.DateTime);
    }

    private static readonly Lazy<TimeZoneInfo> KyivTimeZone = new(() =>
    {
        foreach (var id in new[] { "Europe/Kyiv", "Europe/Kiev", "FLE Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { }
        }
        throw new InvalidOperationException("Не вдалося знайти часовий пояс Києва (потрібен tzdata).");
    });

    internal sealed record NbuRateItem(string? Cc, decimal Rate);
}