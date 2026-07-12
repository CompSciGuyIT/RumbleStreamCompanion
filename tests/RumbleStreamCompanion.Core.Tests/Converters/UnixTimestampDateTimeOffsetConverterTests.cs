using System.Text.Json;
using System.Text.Json.Serialization;
using RumbleStreamCompanion.Core.Models.RumbleApi;
using RumbleStreamCompanion.Core.Converters;
using Xunit;

namespace RumbleStreamCompanion.Core.Tests.Converters;

public class UnixTimestampDateTimeOffsetConverterTests
{
    private static readonly JsonSerializerOptions Options = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var o = new JsonSerializerOptions();
        o.Converters.Add(new UnixTimestampDateTimeOffsetConverter());
        return o;
    }

    // Nullable target — STJ auto-wraps the non-nullable converter for T?.
    private sealed record Wrapper
    {
        [JsonPropertyName("ts")]
        public DateTimeOffset? Ts { get; init; }
    }

    // Non-nullable target — this is the field class that regressed: the nullable-typed
    // converter never applied to it, so numeric Unix timestamps threw.
    private sealed record NonNullableWrapper
    {
        [JsonPropertyName("ts")]
        public DateTimeOffset Ts { get; init; }
    }

    [Fact]
    public void Read_UnixSeconds_ReturnsCorrectDate()
    {
        // 1714992000 = 2024-05-06T08:00:00Z
        var result = JsonSerializer.Deserialize<Wrapper>("{\"ts\":1714992000}", Options);
        Assert.NotNull(result);
        Assert.Equal(
            DateTimeOffset.FromUnixTimeSeconds(1714992000),
            result!.Ts);
    }

    [Fact]
    public void Read_UnixMilliseconds_ReturnsCorrectDate()
    {
        // 1714992000000 = 2024-05-06T08:00:00Z (ms)
        var result = JsonSerializer.Deserialize<Wrapper>("{\"ts\":1714992000000}", Options);
        Assert.NotNull(result);
        Assert.Equal(
            DateTimeOffset.FromUnixTimeMilliseconds(1714992000000),
            result!.Ts);
    }

    [Fact]
    public void Read_NumericString_ParsesAsUnix()
    {
        var result = JsonSerializer.Deserialize<Wrapper>("{\"ts\":\"1714992000\"}", Options);
        Assert.NotNull(result);
        Assert.Equal(
            DateTimeOffset.FromUnixTimeSeconds(1714992000),
            result!.Ts);
    }

    [Fact]
    public void Read_Iso8601String_ParsesAsDate()
    {
        var result = JsonSerializer.Deserialize<Wrapper>("{\"ts\":\"2024-05-06T08:00:00Z\"}", Options);
        Assert.NotNull(result);
        Assert.Equal(
            new DateTimeOffset(2024, 5, 6, 8, 0, 0, TimeSpan.Zero),
            result!.Ts);
    }

    [Fact]
    public void Read_Null_ReturnsNull()
    {
        var result = JsonSerializer.Deserialize<Wrapper>("{\"ts\":null}", Options);
        Assert.NotNull(result);
        Assert.Null(result!.Ts);
    }

    [Fact]
    public void Read_EmptyString_Throws()
    {
        // Non-nullable converter cannot yield null; an empty string is unparseable.
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<Wrapper>("{\"ts\":\"\"}", Options));
    }

    [Fact]
    public void Read_Garbage_Throws()
    {
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<Wrapper>("{\"ts\":\"not-a-date\"}", Options));
    }

    [Fact]
    public void Read_NonNullableProperty_NumericTimestamp_Deserializes()
    {
        // Regression for A.2: a bare numeric Unix timestamp on a NON-nullable field.
        var result = JsonSerializer.Deserialize<NonNullableWrapper>("{\"ts\":1714992000}", Options);
        Assert.NotNull(result);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1714992000), result!.Ts);
    }

    [Fact]
    public void Read_ChatMessage_NumericCreatedOn_Deserializes()
    {
        // ChatMessage.CreatedOn is a non-nullable DateTimeOffset — the exact wire field
        // that threw before the converter was retargeted. Uses converter-equivalent options.
        const string json = "{\"username\":\"a\",\"badges\":[],\"text\":\"hi\",\"created_on\":1714992000}";
        var chat = JsonSerializer.Deserialize<ChatMessage>(json, Options);
        Assert.NotNull(chat);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1714992000), chat!.CreatedOn);
    }

    [Fact]
    public void Read_NonNullableProperty_NullToken_Throws()
    {
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<NonNullableWrapper>("{\"ts\":null}", Options));
    }

    [Fact]
    public void Write_RoundTripsViaUnixSeconds()
    {
        var original = new Wrapper { Ts = DateTimeOffset.FromUnixTimeSeconds(1714992000) };
        var json = JsonSerializer.Serialize(original, Options);
        Assert.Contains("1714992000", json);

        var roundTripped = JsonSerializer.Deserialize<Wrapper>(json, Options);
        Assert.Equal(original.Ts, roundTripped!.Ts);
    }

    [Fact]
    public void Write_NullEmitsJsonNull()
    {
        var original = new Wrapper { Ts = null };
        var json = JsonSerializer.Serialize(original, Options);
        Assert.Contains("null", json);
    }
}
