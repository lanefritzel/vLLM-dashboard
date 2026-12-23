using Dashboard.Infrastructure.Scrapers;

namespace Dashboard.Core.Tests;

/// <summary>Xenithium Integration doc, section 4.6: a real captured tick body, trimmed.</summary>
public class XenithiumLiveTickTests
{
    private const string RealTickBody =
        """{"schema":"xenithium.tick/1","t_ms":1797967569972,"interval_ms":500,"step_ms":{"p50":11.375,"p95":11.9375},"decode_floor_ms":4.769338066225166,"tokens_per_step":2.2439,"gen_tok_s":182.23,"prompt_tok_s":0.0,"prompt_cached_tok_s":0.0}""";

    [Fact]
    public void TryParseGenTokS_ReadsTheRealCapturedTickBody()
    {
        Assert.True(XenithiumLiveTick.TryParseGenTokS(RealTickBody, out var tokS));
        Assert.Equal(182.23, tokS);
    }

    [Theory]
    [InlineData("""{"schema":"xenithium.state/1","state":"serving"}""")] // a state event, not a tick
    [InlineData("not json at all")]
    [InlineData("""{"gen_tok_s":"not a number"}""")]
    [InlineData("")]
    public void TryParseGenTokS_ReturnsFalse_ForAnythingWithoutANumericGenTokS(string body) =>
        Assert.False(XenithiumLiveTick.TryParseGenTokS(body, out _));
}
