using System.Text.Json;
using System.Text.Json.Serialization;

namespace RumbleStreamCompanion.Core.Converters;

/// <summary>
/// Deserializes a JSON number into an <see cref="int"/>, rounding if the wire value
/// arrives as a decimal/float. This handles the Rumble API quirk where
/// <c>amount_dollars</c> is documented as <c>int</c> but may occasionally arrive
/// as a fractional number.
/// </summary>
public sealed class IntOrDecimalConverter : JsonConverter<int>
{
    public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.Number when reader.TryGetInt32(out int intValue) => intValue,
            JsonTokenType.Number when reader.TryGetDouble(out double doubleValue) => (int)Math.Round(doubleValue),
            JsonTokenType.String when int.TryParse(reader.GetString(), out int parsedInt) => parsedInt,
            JsonTokenType.String when double.TryParse(
                reader.GetString(),
                System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture,
                out double parsedDouble) => (int)Math.Round(parsedDouble),
            JsonTokenType.Null => 0,
            _ => throw new JsonException(
                $"Cannot convert token type '{reader.TokenType}' to {nameof(Int32)}.")
        };
    }

    public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options)
        => writer.WriteNumberValue(value);
}
