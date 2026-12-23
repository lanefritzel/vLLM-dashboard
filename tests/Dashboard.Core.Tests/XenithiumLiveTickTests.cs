using Dashboard.Infrastructure.Scrapers;

namespace Dashboard.Core.Tests;

/// <summary>Xenithium Integration doc, section 4.6: a real captured tick body, trimmed.</summary>
public class XenithiumLiveTickTests
{
    private const string RealTickBody =
        """{"schema":"xenithium.tick/1","t_ms":1797967569972,"interval_ms":500,"step_ms":{"p50":11.375,"p95":11.9375},"decode_floor_ms":4.769338066225166,"tokens_per_step":2.2439,"gen_tok_s":182.23,"prompt_tok_s":0.0,"prompt_cached_tok_s":0.0}""";

    /// <summary>The full "busy tick captured live" body from section 4.6, slots array included.</summary>
    private const string RealBusyTickBody =
        """{"schema":"xenithium.tick/1","t_ms":1797967569972,"interval_ms":500,"step_ms":{"p50":11.375,"p95":11.9375},"decode_floor_ms":4.769338066225166,"tokens_per_step":2.2439,"gen_tok_s":182.23,"prompt_tok_s":0.0,"prompt_cached_tok_s":0.0,"loop_s":{"prefill":0.0,"restore":0.0,"decode":0.36,"idle":0.14},"kv":{"pool_tokens":1048576,"used_tokens":456000,"lent_tokens":null},"queue":{"running":1,"waiting":0,"limit":128},"slots":[{"slot":0,"request_id":"chatcmpl-3d3c6592","state":"decode","tokens":124,"context_tokens":534,"tok_s":199.16,"tokens_per_step":2.21,"ttft_ms":37.14,"client":"127.0.0.1","prefill_tokens":null,"prefill_total_tokens":null}]}""";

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

    [Fact]
    public void TryParseDecodeStep_ReadsTheRealCapturedTickBody()
    {
        Assert.True(XenithiumLiveTick.TryParseDecodeStep(RealTickBody, out var p50, out var p95, out var floor));
        Assert.Equal(11.375, p50);
        Assert.Equal(11.9375, p95);
        Assert.Equal(4.769338066225166, floor);
    }

    [Theory]
    [InlineData("""{"schema":"xenithium.state/1","state":"serving"}""")] // a state event, not a tick
    [InlineData("not json at all")]
    [InlineData("""{"step_ms":{"p50":11.375,"p95":11.9375}}""")] // no decode_floor_ms
    [InlineData("""{"decode_floor_ms":4.77}""")] // no step_ms
    [InlineData("""{"step_ms":{"p50":11.375},"decode_floor_ms":4.77}""")] // step_ms missing p95
    [InlineData("")]
    public void TryParseDecodeStep_ReturnsFalse_ForAnythingMissingAnyOfTheThreeFields(string body) =>
        Assert.False(XenithiumLiveTick.TryParseDecodeStep(body, out _, out _, out _));

    [Fact]
    public void TryParseTokensPerStep_ReadsTheRealCapturedTickBody()
    {
        Assert.True(XenithiumLiveTick.TryParseTokensPerStep(RealTickBody, out var tokensPerStep));
        Assert.Equal(2.2439, tokensPerStep);
    }

    [Theory]
    [InlineData("""{"schema":"xenithium.state/1","state":"serving"}""")] // a state event, not a tick
    [InlineData("not json at all")]
    [InlineData("""{"tokens_per_step":"not a number"}""")]
    [InlineData("")]
    public void TryParseTokensPerStep_ReturnsFalse_ForAnythingWithoutANumericTokensPerStep(string body) =>
        Assert.False(XenithiumLiveTick.TryParseTokensPerStep(body, out _));

    [Fact]
    public void TryParseSlots_ReadsTheRealCapturedBusyTickBody()
    {
        Assert.True(XenithiumLiveTick.TryParseSlots(RealBusyTickBody, out var slots));
        var slot = Assert.Single(slots);
        Assert.Equal(0, slot.Slot);
        Assert.Equal("decode", slot.State);
        Assert.Equal(124, slot.Tokens);
        Assert.Equal(534, slot.ContextTokens);
        Assert.Equal(199.16, slot.TokS);
        Assert.Equal(2.21, slot.TokensPerStep);
        Assert.Equal(37.14, slot.TtftMs);
        Assert.Equal("chatcmpl-3d3c6592", slot.RequestId);
        Assert.Equal("127.0.0.1", slot.Client);
        Assert.Null(slot.PrefillTokens);
        Assert.Null(slot.PrefillTotalTokens);
    }

    [Fact]
    public void TryParseSlots_ReturnsTrue_WithAnEmptyArray_ZeroActiveStreamsIsARealReading()
    {
        Assert.True(XenithiumLiveTick.TryParseSlots("""{"slots":[]}""", out var slots));
        Assert.Empty(slots);
    }

    [Fact]
    public void TryParseSlots_OmitsRequestIdAndClient_WhenTheConnectionIsntAdmin()
    {
        const string nonAdmin = """{"slots":[{"slot":0,"state":"decode","tokens":124,"context_tokens":534,"tok_s":199.16}]}""";
        Assert.True(XenithiumLiveTick.TryParseSlots(nonAdmin, out var slots));
        var slot = Assert.Single(slots);
        Assert.Null(slot.RequestId);
        Assert.Null(slot.Client);
        Assert.Equal(199.16, slot.TokS);
    }

    [Fact]
    public void TryParseSlots_SkipsAMalformedEntry_ButKeepsTheRest()
    {
        const string body = """{"slots":[{"slot":"not-a-number","state":"decode","tokens":1,"context_tokens":1},{"slot":1,"state":"prefill","tokens":0,"context_tokens":10}]}""";
        Assert.True(XenithiumLiveTick.TryParseSlots(body, out var slots));
        var slot = Assert.Single(slots);
        Assert.Equal(1, slot.Slot);
        Assert.Equal("prefill", slot.State);
    }

    [Theory]
    [InlineData("""{"schema":"xenithium.state/1","state":"serving"}""")] // a state event, not a tick
    [InlineData("not json at all")]
    [InlineData("""{"gen_tok_s":182.23}""")] // a tick body with no slots array at all
    [InlineData("")]
    public void TryParseSlots_ReturnsFalse_WhenThereIsNoSlotsArray(string body) =>
        Assert.False(XenithiumLiveTick.TryParseSlots(body, out _));
}
