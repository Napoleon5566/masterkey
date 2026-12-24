namespace Masterkey.Core.Economy;

/// <summary>手冊分類同 M203；找不到時用武器配件根分類（MK-S023）。</summary>
public static class HandbookPlanner
{
    public const string FallbackCategory = "5b5f71a686f77447ed5636ab";

    public static (string Category, Warning? Warning) Category(string? m203Category) =>
        m203Category is { Length: > 0 }
            ? (m203Category, null)
            : (FallbackCategory, new Warning("MK-S023", Severity.Warn, $"handbook category of M203 not found; using {FallbackCategory}"));

    /// <summary>手冊價格換算成盧布，匯率取自 server 當前的貨幣手冊價（不寫死匯率）。</summary>
    public static double PriceRoubles(int price, string currency, Func<string, double?> currencyRate) => currency switch
    {
        "RUB" => price,
        "USD" => price * (currencyRate(ResearchIds.Usd) ?? throw new InvalidOperationException("USD rate not found")),
        "EUR" => price * (currencyRate(ResearchIds.Eur) ?? throw new InvalidOperationException("EUR rate not found")),
        _ => throw new ArgumentOutOfRangeException(nameof(currency), currency, "unknown currency"),
    };

    public static string CurrencyTemplate(string currency) => currency switch
    {
        "RUB" => ResearchIds.Rub,
        "USD" => ResearchIds.Usd,
        "EUR" => ResearchIds.Eur,
        _ => throw new ArgumentOutOfRangeException(nameof(currency), currency, "unknown currency"),
    };
}
