namespace Dashboard.Core.Models;

/// <summary>One entry of a Xenithium tick's <c>slots</c> array -- one active generation stream
/// (Xenithium Integration doc, section 4.6, a real busy-tick capture: <c>{"slot":0,"request_id":
/// "chatcmpl-3d3c6592...","state":"decode","tokens":124,"context_tokens":534,"tok_s":199.16,
/// "tokens_per_step":2.21,"ttft_ms":37.14,"client":"127.0.0.1","prefill_tokens":null,
/// "prefill_total_tokens":null}</c>). Lives in Core (not Infrastructure, where it's parsed --
/// Dashboard.Infrastructure.Scrapers.XenithiumLiveTick) so IXenithiumLiveTickCache can carry it
/// without Core depending on Infrastructure. <see cref="RequestId"/> and <see cref="Client"/>
/// are admin-only fields per the doc -- null for a non-admin connection rather than a real
/// absence.</summary>
public sealed record XenithiumSlot(
    int Slot,
    string State,
    int Tokens,
    int ContextTokens,
    double? TokS,
    double? TokensPerStep,
    double? TtftMs,
    string? RequestId,
    string? Client,
    int? PrefillTokens,
    int? PrefillTotalTokens);
