using System.Text.RegularExpressions;
using Serilog.Core;
using Serilog.Events;

namespace LedgerVault.Infrastructure.Logging;

public static partial class SensitiveDataMasker
{
    private const string RedactedValue = "[REDACTED]";

    private static readonly HashSet<string> SensitiveKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "key", "masterKey", "vmk", "kek", "dek", "pin", "password", "passphrase",
        "token", "secret", "recoveryKey", "amount", "amountMinor", "baseAmountMinor", "balance"
    };

    [GeneratedRegex(@"(?i)(key|pin|password|passphrase|token|secret|recoveryKey|vmk|kek)\s*[:=]\s*[""']?[^\s,""';}]+", RegexOptions.CultureInvariant)]
    private static partial Regex KeyValueSecretRegex();

    public static bool IsSensitiveKey(string propertyName) => SensitiveKeys.Contains(propertyName);

    public static string MaskText(string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return input;
        }

        return KeyValueSecretRegex().Replace(input, m => $"{m.Groups[1].Value}={RedactedValue}");
    }

    public static LogEventPropertyValue MaskPropertyValue(string key, LogEventPropertyValue value)
    {
        if (IsSensitiveKey(key))
        {
            return new ScalarValue(RedactedValue);
        }

        if (value is ScalarValue { Value: string text })
        {
            return new ScalarValue(MaskText(text));
        }

        if (value is StructureValue sv)
        {
            var maskedProps = sv.Properties
                .Select(p => new LogEventProperty(p.Name, MaskPropertyValue(p.Name, p.Value)))
                .ToList();
            return new StructureValue(maskedProps, sv.TypeTag);
        }

        if (value is SequenceValue seq)
        {
            var maskedElems = seq.Elements
                .Select(e => MaskPropertyValue(key, e))
                .ToList();
            return new SequenceValue(maskedElems);
        }

        return value;
    }
}

public sealed class SensitiveDataMaskingEnricher : ILogEventEnricher
{
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        var keys = logEvent.Properties.Keys.ToList();
        foreach (var key in keys)
        {
            var original = logEvent.Properties[key];
            var masked = SensitiveDataMasker.MaskPropertyValue(key, original);
            if (!ReferenceEquals(original, masked))
            {
                logEvent.AddOrUpdateProperty(new LogEventProperty(key, masked));
            }
        }

        if (logEvent.Exception is { Message: { Length: > 0 } exMsg })
        {
            var maskedEx = SensitiveDataMasker.MaskText(exMsg);
            if (!string.Equals(maskedEx, exMsg, StringComparison.Ordinal))
            {
                logEvent.AddOrUpdateProperty(propertyFactory.CreateProperty("MaskedExceptionMessage", maskedEx));
            }
        }
    }
}

public sealed class CorrelationIdEnricher(CorrelationContext correlationContext) : ILogEventEnricher
{
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("CorrelationId", correlationContext.CorrelationId));
    }
}
