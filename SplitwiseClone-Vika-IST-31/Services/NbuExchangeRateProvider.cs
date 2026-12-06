using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Caching.Memory;
using SplitwiseClone.Exceptions;

namespace SplitwiseClone.Services;

public interface IExchangeRateProvider
{
    Task<decimal> GetRateAsync(string fromCurrency, string toCurrency, DateOnly date, CancellationToken ct = default);
}

public class NbuExchangeRateProvider(
    HttpClient httpClient,
    IMemoryCache cache,
    IConfiguration configuration) : IExchangeRateProvider
{
    private static readonly TimeZoneInfo KyivTimeZone = GetKyivTimeZone();

    public async Task<decimal> GetRateAsync(string fromCurrency, string toCurrency, DateOnly date, CancellationToken ct = default)
    {
        var from = fromCurrency.Trim().ToUpperInvariant();
        var to = toCurrency.Trim().ToUpperInvariant();

        if (from == to)
            return 1m;

        var todayKyiv = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, KyivTimeZone));
        var effectiveDate = date > todayKyiv ? todayKyiv : date;

        var fromToUah = await GetRateToUahAsync(from, effectiveDate, todayKyiv, ct);
        var toToUah = await GetRateToUahAsync(to, effectiveDate, todayKyiv, ct);

        return Math.Round(fromToUah / toToUah, 6, MidpointRounding.AwayFromZero);
    }

    private async Task<decimal> GetRateToUahAsync(string currency, DateOnly date, DateOnly todayKyiv, CancellationToken ct)
    {
        if (currency == "UAH")
            return 1m;

        var cacheKey = $"nbu_rate:{currency}:{date:yyyyMMdd}";
        if (cache.TryGetValue(cacheKey, out decimal cachedRate))
            return cachedRate;

        var baseUrl = configuration["NbuApi:BaseUrl"]
            ?? "https://bank.gov.ua/NBUStatService/v1/statdirectory/exchange";

        var url = $"{baseUrl}?valcode={currency}&date={date:yyyyMMdd}&json";

        List<NbuRateItem>? items;
        try
        {
            using var response = await httpClient.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode)
                throw new ExchangeRateUnavailableException($"Сервіс НБУ повернув помилку {(int)response.StatusCode}.");

            items = await response.Content.ReadFromJsonAsync<List<NbuRateItem>>(cancellationToken: ct);
        }
        catch (ExchangeRateUnavailableException)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            throw new ExchangeRateUnavailableException("Не вдалося отримати курс валют від НБУ. Спробуйте пізніше.", ex);
        }

        if (items is null || items.Count == 0)
            throw new CustomValidationException([$"Курс для валюти '{currency}' на дату {date:yyyy-MM-dd} не знайдено."]);

        var rate = items[0].Rate;
        var ttl = date < todayKyiv ? TimeSpan.FromHours(24) : TimeSpan.FromHours(1);
        cache.Set(cacheKey, rate, ttl);

        return rate;
    }

    private static TimeZoneInfo GetKyivTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Europe/Kyiv");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("FLE Standard Time");
        }
    }

    private sealed class NbuRateItem
    {
        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }
    }
}