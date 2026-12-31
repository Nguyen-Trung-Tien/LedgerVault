using System.Globalization;

namespace LedgerVault.Application.Validation;

/// <summary>
/// Pure decimal/long safe parser for smart currency inputs.
/// Supports Vietnamese/English magnitude shorthands (50k, 1.5tr, 1,5tr, 2ty, 3m, 1b)
/// and basic arithmetic expressions (+, -, *, /, parentheses) with ZERO eval/float/double.
/// </summary>
public static class SmartAmountParser
{
    private const int MaxExpressionLength = 128;

    public static bool IsExpressionOrShorthand(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        foreach (var ch in raw)
        {
            if (ch is '+' or '-' or '*' or '/' or '(' or ')' or 'x' or 'X' or '×' or '÷'
                || char.IsLetter(ch))
            {
                return true;
            }
        }

        return false;
    }

    public static bool TryEvaluateMinor(string? raw, string? currencyCode, out long amountMinor, out bool wasExpression)
    {
        amountMinor = 0;
        wasExpression = IsExpressionOrShorthand(raw);

        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length > MaxExpressionLength)
        {
            return false;
        }

        // Normalize visual operators and strip common currency symbols/whitespace.
        var normalized = trimmed
            .Replace("₫", string.Empty, StringComparison.Ordinal)
            .Replace("$", string.Empty, StringComparison.Ordinal)
            .Replace("€", string.Empty, StringComparison.Ordinal)
            .Replace("¥", string.Empty, StringComparison.Ordinal)
            .Replace("×", "*", StringComparison.Ordinal)
            .Replace("÷", "/", StringComparison.Ordinal)
            .Replace("−", "-", StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal);

        if (string.IsNullOrEmpty(normalized))
        {
            return false;
        }

        var isZeroDecimal = IsZeroDecimalCurrency(currencyCode);

        // If it's a plain formatted number (no expression/shorthand), parse using currency-aware separator rules.
        if (!wasExpression)
        {
            return TryParsePlainNumber(normalized, isZeroDecimal, out amountMinor);
        }

        var parser = new ExpressionParser(normalized);
        if (!parser.TryParse(out var result) || result < 0m)
        {
            return false;
        }

        try
        {
            var scaled = isZeroDecimal ? result : result * 100m;
            var rounded = decimal.Round(scaled, 0, MidpointRounding.AwayFromZero);
            if (rounded > long.MaxValue || rounded < 0m)
            {
                return false;
            }

            amountMinor = (long)rounded;
            return true;
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    private static bool TryParsePlainNumber(string input, bool isZeroDecimal, out long amountMinor)
    {
        amountMinor = 0;
        if (isZeroDecimal)
        {
            // Reject ambiguous fractional decimals on zero-decimal currencies (e.g. "1.5" or "10,5" on VND).
            // Allow valid thousands-grouped integers like "1.500.000" or "50,000".
            var lastSepIdx = Math.Max(input.LastIndexOf('.'), input.LastIndexOf(','));
            if (lastSepIdx >= 0)
            {
                var trailingDigits = input[(lastSepIdx + 1)..];
                if (trailingDigits.Length is 1 or 2 && trailingDigits.All(char.IsDigit))
                {
                    return false;
                }
            }

            var digits = new string(input.Where(char.IsDigit).ToArray());
            return digits.Length > 0 && long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out amountMinor);
        }

        string cleaned;
        var lastComma = input.LastIndexOf(',');
        var lastDot = input.LastIndexOf('.');
        if (lastComma >= 0 && lastDot >= 0)
        {
            // Both separators present: rightmost is decimal, the other is thousands separator
            cleaned = lastDot > lastComma
                ? input.Replace(",", string.Empty, StringComparison.Ordinal)
                : input.Replace(".", string.Empty, StringComparison.Ordinal).Replace(',', '.');
        }
        else if (lastComma >= 0)
        {
            var commaCount = input.Count(c => c == ',');
            var trailing = input[(lastComma + 1)..];
            // Single comma with 1-2 trailing digits (e.g. "10,50" or "10,5") is a VN/EU decimal separator
            cleaned = commaCount == 1 && trailing.Length is 1 or 2
                ? input.Replace(',', '.')
                : input.Replace(",", string.Empty, StringComparison.Ordinal);
        }
        else
        {
            cleaned = input;
        }

        if (!decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out var dec) || dec < 0m)
        {
            return false;
        }

        try
        {
            var scaled = decimal.Round(dec * 100m, 0, MidpointRounding.AwayFromZero);
            if (scaled > long.MaxValue || scaled < 0m)
            {
                return false;
            }

            amountMinor = (long)scaled;
            return true;
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    private static bool IsZeroDecimalCurrency(string? code) =>
        string.Equals(code, "VND", StringComparison.OrdinalIgnoreCase)
        || string.Equals(code, "JPY", StringComparison.OrdinalIgnoreCase);

    private struct ExpressionParser(string input)
    {
        private readonly string _s = input;
        private int _pos = 0;

        public bool TryParse(out decimal value)
        {
            value = 0m;
            if (!TryParseAddSub(out value))
            {
                return false;
            }

            return _pos == _s.Length;
        }

        private bool TryParseAddSub(out decimal left)
        {
            if (!TryParseMulDiv(out left))
            {
                return false;
            }

            while (_pos < _s.Length && (_s[_pos] == '+' || _s[_pos] == '-'))
            {
                var op = _s[_pos++];
                if (!TryParseMulDiv(out var right))
                {
                    return false;
                }

                try
                {
                    left = checked(op == '+' ? left + right : left - right);
                }
                catch (OverflowException)
                {
                    return false;
                }
            }

            return true;
        }

        private bool TryParseMulDiv(out decimal left)
        {
            if (!TryParsePrimary(out left))
            {
                return false;
            }

            while (_pos < _s.Length && (_s[_pos] is '*' or '/' or 'x' or 'X'))
            {
                var op = _s[_pos++];
                if (!TryParsePrimary(out var right))
                {
                    return false;
                }

                try
                {
                    if (op is '*' or 'x' or 'X')
                    {
                        left = checked(left * right);
                    }
                    else
                    {
                        if (right == 0m)
                        {
                            return false;
                        }

                        left /= right;
                    }
                }
                catch (OverflowException)
                {
                    return false;
                }
            }

            return true;
        }

        private bool TryParsePrimary(out decimal value)
        {
            value = 0m;
            if (_pos >= _s.Length)
            {
                return false;
            }

            if (_s[_pos] == '+')
            {
                _pos++;
                return TryParsePrimary(out value);
            }

            if (_s[_pos] == '-')
            {
                _pos++;
                if (!TryParsePrimary(out var inner))
                {
                    return false;
                }

                value = -inner;
                return true;
            }

            if (_s[_pos] == '(')
            {
                _pos++;
                if (!TryParseAddSub(out value))
                {
                    return false;
                }

                if (_pos >= _s.Length || _s[_pos] != ')')
                {
                    return false;
                }

                _pos++;
                return TryApplyOptionalSuffix(ref value);
            }

            return TryParseNumberWithSuffix(out value);
        }

        private bool TryParseNumberWithSuffix(out decimal value)
        {
            value = 0m;
            var start = _pos;
            var sepCount = 0;

            while (_pos < _s.Length && (char.IsDigit(_s[_pos]) || _s[_pos] is '.' or ','))
            {
                if (_s[_pos] is '.' or ',')
                {
                    sepCount++;
                }

                _pos++;
            }

            if (_pos == start)
            {
                return false;
            }

            var numText = _s[start.._pos];

            // Handle single separator (both 1.5 and 1,5 mean decimal), vs multiple thousand separators (1.000.000)
            if (sepCount == 1)
            {
                var sepIdx = numText.IndexOfAny(['.', ',']);
                var fracLen = numText.Length - sepIdx - 1;
                numText = fracLen == 3 && !HasSuffixAhead()
                    ? numText.Replace(".", string.Empty, StringComparison.Ordinal).Replace(",", string.Empty, StringComparison.Ordinal)
                    : numText.Replace(',', '.');
            }
            else if (sepCount > 1)
            {
                numText = numText.Replace(".", string.Empty, StringComparison.Ordinal).Replace(",", string.Empty, StringComparison.Ordinal);
            }

            if (!decimal.TryParse(numText, NumberStyles.Number, CultureInfo.InvariantCulture, out value))
            {
                return false;
            }

            return TryApplyOptionalSuffix(ref value);
        }

        private static bool IsSuffixLetter(char ch) => char.IsLetter(ch) && ch is not ('x' or 'X');

        private readonly bool HasSuffixAhead() =>
            _pos < _s.Length && IsSuffixLetter(_s[_pos]);

        private bool TryApplyOptionalSuffix(ref decimal value)
        {
            if (_pos >= _s.Length || !IsSuffixLetter(_s[_pos]))
            {
                return true;
            }

            var start = _pos;
            while (_pos < _s.Length && IsSuffixLetter(_s[_pos]))
            {
                _pos++;
            }

            var suffix = _s[start.._pos].ToLowerInvariant();
            decimal multiplier = suffix switch
            {
                "k" or "nghin" or "nghìn" => 1_000m,
                "tr" or "m" or "trieu" or "triệu" => 1_000_000m,
                "ty" or "tỷ" or "b" => 1_000_000_000m,
                _ => -1m
            };

            if (multiplier < 0m)
            {
                return false;
            }

            try
            {
                value = checked(value * multiplier);
                return true;
            }
            catch (OverflowException)
            {
                return false;
            }
        }
    }
}
