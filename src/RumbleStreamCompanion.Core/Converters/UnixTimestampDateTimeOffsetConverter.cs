using System.Text.Json;
using System.Text.Json.Serialization;

namespace RumbleStreamCompanion.Core.Converters;

/// <summary>
/// Deserializes a JSON value into a nullable <see cref="DateTimeOffset"/>, accepting:
///   • a Unix timestamp <b>number</b> in seconds (Rumble's current wire format for
///     fields like <c>now</c> and <c>created_on</c>)
///   • a Unix timestamp <b>number</b> in milliseconds (auto-detected by magnitude)
///   • a Unix timestamp wrapped in a string (e.g. <c>"1714992000"</c>)
///   • an ISO 8601 string (e.g. <c>"2025-05-06T09:30:00Z"</c>) — for forward
///     compatibility if Rumble ever switches representations
///   • <c>null</c>
///
/// This exists because the Rumble livestream API returns <c>now</c> as a JSON
/// number, but the C# property is typed <c>DateTimeOffset?</c>. Without this
/// converter, System.Text.Json throws:
///   <c>Cannot get the value of a token type 'Number' as a string.</c>
///
/// Threshold for ms-vs-seconds auto-detection: any value &gt; 10^11 (≈ year 5138
/// in seconds) is treated as milliseconds. This keeps us safe for any timestamp
/// from 1970 through year 5138 in seconds, and from 1973 onwards in milliseconds.
///
/// Declared as <c>JsonConverter&lt;DateTimeOffset&gt;</c> (non-nullable). STJ auto-wraps a
/// registered <c>T</c> converter for <c>T?</c> properties, so nullable fields keep working
/// (a JSON <c>null</c> token for a nullable property is handled by the wrapper without
/// entering this converter). Registering it as the nullable form instead silently skipped
/// the four <b>non-nullable</b> <see cref="DateTimeOffset"/> wire fields
/// (<c>ChatMessage.CreatedOn</c>, <c>Follower.FollowedOn</c>, <c>Subscriber.SubscribedOn</c>,
/// <c>Rant.CreatedOn</c>), which then fell back to the default parser and threw on numeric
/// Unix timestamps — exactly the chat/follower/sub/rant payloads that matter.
/// </summary>
public sealed class UnixTimestampDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{
    private const long MillisecondThreshold = 100_000_000_000L; // 10^11

    public override DateTimeOffset Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                // Reached only for a NON-nullable target (the wrapper intercepts null for
                // nullable properties). A null here is a genuine data error.
                throw new JsonException("null timestamp for non-nullable field.");

            case JsonTokenType.Number:
                if (reader.TryGetInt64(out long longValue))
                {
                    return FromUnix(longValue);
                }
                if (reader.TryGetDouble(out double doubleValue))
                {
                    return FromUnix((long)Math.Round(doubleValue));
                }
                throw new JsonException(
                    $"Cannot convert numeric token to {nameof(DateTimeOffset)}.");

            case JsonTokenType.String:
                var stringValue = reader.GetString();
                if (string.IsNullOrWhiteSpace(stringValue))
                {
                    throw new JsonException(
                        $"Cannot parse an empty string as a {nameof(DateTimeOffset)}.");
                }
                if (long.TryParse(
                        stringValue,
                        System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture,
                        out long parsedLong))
                {
                    return FromUnix(parsedLong);
                }
                if (DateTimeOffset.TryParse(
                        stringValue,
                        System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AssumeUniversal,
                        out DateTimeOffset parsedDate))
                {
                    return parsedDate;
                }
                throw new JsonException(
                    $"Cannot parse '{stringValue}' as a {nameof(DateTimeOffset)}.");

            default:
                throw new JsonException(
                    $"Cannot convert token type '{reader.TokenType}' to {nameof(DateTimeOffset)}.");
        }
    }

    public override void Write(
        Utf8JsonWriter writer,
        DateTimeOffset value,
        JsonSerializerOptions options)
    {
        // Always emit as Unix seconds — round-trips cleanly for callers that
        // re-deserialize through this converter.
        writer.WriteNumberValue(value.ToUnixTimeSeconds());
    }

    private static DateTimeOffset FromUnix(long value)
    {
        return value >= MillisecondThreshold
            ? DateTimeOffset.FromUnixTimeMilliseconds(value)
            : DateTimeOffset.FromUnixTimeSeconds(value);
    }
}
