using System.Text.Json;
using System.Text.Json.Serialization;

namespace RumbleStreamCompanion.Core.Converters;

/// <summary>
/// Deserializes a JSON value into a <see cref="decimal"/>, tolerating the same wire
/// variations as <see cref="IntOrDecimalConverter"/> but <b>without</b> losing cents:
///   • a JSON integer number → decimal
///   • a JSON floating-point number (e.g. <c>4.99</c>) → decimal
///   • a numeric string (e.g. <c>"4.99"</c>) → decimal
///   • <c>null</c> → <c>0m</c>
///
/// Used for the <c>amount_dollars</c> fields on Rant/Subscriber wire models. The old
/// <see cref="IntOrDecimalConverter"/> rounded a $4.99 rant to $5; the corresponding
/// events (<c>RantReceived</c>/<c>SubscriberAdded</c>) already carry <c>decimal</c>, so
/// the authoritative <c>amount_cents</c> stays the source of truth and dollars keep cents.
/// </summary>
public sealed class FlexibleDecimalConverter : JsonConverter<decimal>
{
    public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.Number when reader.TryGetDecimal(out decimal decValue) => decValue,
            JsonTokenType.Number when reader.TryGetDouble(out double doubleValue) => (decimal)doubleValue,
            JsonTokenType.String when decimal.TryParse(
                reader.GetString(),
                System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture,
                out decimal parsed) => parsed,
            JsonTokenType.Null => 0m,
            _ => throw new JsonException(
                $"Cannot convert token type '{reader.TokenType}' to {nameof(Decimal)}.")
        };
    }

    public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options)
        => writer.WriteNumberValue(value);
}
