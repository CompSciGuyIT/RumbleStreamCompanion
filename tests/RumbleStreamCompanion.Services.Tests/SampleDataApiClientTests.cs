using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Results;

namespace RumbleStreamCompanion.Services.Tests;

/// <summary>B4 — the demo-mode chat-burst knob on <see cref="SampleDataApiClient"/>.</summary>
public class SampleDataApiClientTests
{
    private static SampleDataApiClient Make(SampleBurstOptions? burst = null)
    {
        var opts = Options.Create(new RumbleApiOptions
        {
            UseSampleData = true,
            SampleDataPath = "does-not-exist-sample.json",   // load fails → minimal live snapshot fallback
            SampleBurst = burst ?? new SampleBurstOptions()
        });
        return new SampleDataApiClient(opts, NullLogger<SampleDataApiClient>.Instance);
    }

    private static int ChatCount(RumbleApiResult r)
        => ((RumbleApiResult.Success)r).Data.Livestreams[0].Chat!.RecentMessages.Count;

    [Fact]
    public async Task SampleBurst_InjectsBurst_OnBurstPolls()
    {
        var client = Make(new SampleBurstOptions { EveryNPolls = 2, Messages = 12 });
        await client.PollAsync(default);                 // poll 1 — not a burst poll (1 % 2 != 0)
        var r2 = await client.PollAsync(default);        // poll 2 — burst (2 % 2 == 0)

        ChatCount(r2).Should().BeGreaterThan(11);        // the 12-message burst landed in the snapshot
    }

    [Fact]
    public async Task NoBurst_ByDefault_KeepsSteadyCadence()
    {
        var client = Make();                             // SampleBurst disabled (0/0)
        RumbleApiResult last = null!;
        for (var i = 0; i < 4; i++) last = await client.PollAsync(default);

        ChatCount(last).Should().BeLessThan(12);         // only the steady one-per-3-polls cadence
    }

    [Fact]
    public async Task Burst_DoesNotFire_OnNonMultiplePolls()
    {
        var client = Make(new SampleBurstOptions { EveryNPolls = 5, Messages = 20 });
        var r1 = await client.PollAsync(default);        // poll 1 — 1 % 5 != 0, no burst
        ChatCount(r1).Should().BeLessThan(20);
    }
}
