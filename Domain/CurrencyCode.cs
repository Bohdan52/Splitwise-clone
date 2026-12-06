namespace task2.Domain;

public static class CurrencyCode
{
    public const string Uah = "UAH";

    public static bool IsValid(string? code) =>
        code is { Length: 3 } && code.All(char.IsAsciiLetter);

    public static string Normalize(string code) => code.Trim().ToUpperInvariant();
}