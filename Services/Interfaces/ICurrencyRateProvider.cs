namespace task2.Services.Interfaces;

public interface ICurrencyRateProvider
{
    Task<decimal> GetRateAsync(
        string fromCurrency, string toCurrency, DateOnly date, CancellationToken cancellationToken = default);
}