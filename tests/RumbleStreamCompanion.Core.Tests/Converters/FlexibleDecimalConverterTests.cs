using System.Text.Json;
using System.Text.Json.Serialization;
using RumbleStreamCompanion.Core.Converters;
using Xunit;

namespace RumbleStreamCompanion.Core.Tests.Converters;

public class FlexibleDecimalConverterTests
{
    private static readonly JsonSerializerOptions Options = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var o = new JsonSerializerOptions();
        o.Converters.Add(new FlexibleDecimalConverter());
        return o;
    }

    private sealed record Wrapper
    {
        [JsonPropertyName("d")]
        public decimal D { get; init; }
    }

    [Fact]
    public void Read_Integer_ReturnsDecimal()
    {
        var result = JsonSerializer.Deserialize<Wrapper>("{\"d\":5}", Options);
        Assert.Equal(5m, result!.D);
    }

    [Fact]
    public void Read_Double_PreservesCents()
    {
        // The whole point: $4.99 must not round to $5.
        var result = JsonSerializer.Deserialize<Wrapper>("{\"d\":4.99}", Options);
        Assert.Equal(4.99m, result!.D);
    }

    [Fact]
    public void Read_NumericString_ParsesDecimal()
    {
        var result = JsonSerializer.Deserialize<Wrapper>("{\"d\":\"4.99\"}", Options);
        Assert.Equal(4.99m, result!.D);
    }

    [Fact]
    public void Read_Null_ReturnsZero()
    {
        var result = JsonSerializer.Deserialize<Wrapper>("{\"d\":null}", Options);
        Assert.Equal(0m, result!.D);
    }

    [Fact]
    public void Write_EmitsNumber()
    {
        var json = JsonSerializer.Serialize(new Wrapper { D = 4.99m }, Options);
        Assert.Contains("4.99", json);
    }
}
