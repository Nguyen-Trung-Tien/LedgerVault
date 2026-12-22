namespace LedgerVault.Domain.Primitives;

public readonly record struct Currency(string Code, int Exponent)
{
    public static readonly Currency Vnd = new("VND", 0);
    public static readonly Currency Usd = new("USD", 2);

    public static Currency FromCode(string code) =>
        code.Trim().ToUpperInvariant() switch
        {
            "VND" => Vnd,
            "USD" => Usd,
            _ => throw new ArgumentException($"Unsupported currency code: {code}", nameof(code))
        };

    public static bool TryFromCode(string? code, out Currency currency)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            currency = default;
            return false;
        }

        switch (code.Trim().ToUpperInvariant())
        {
            case "VND":
                currency = Vnd;
                return true;
            case "USD":
                currency = Usd;
                return true;
            default:
                currency = default;
                return false;
        }
    }

    public override string ToString() => Code;
}
