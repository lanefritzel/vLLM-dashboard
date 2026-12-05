using Dashboard.Core.Models;
using Dashboard.Core.Onboarding;
using Dashboard.Core.Supervisor;

namespace Dashboard.Core.Tests;

/// <summary>P4: the dashboard checks the engine a supervisor reports against the one the user
/// picked, instead of silently trusting the selection.</summary>
public class EngineMismatchTests
{
    private static SupervisorEngineInfo Reported(string name) => new() { Name = name };

    [Theory]
    [InlineData(SourceType.Vllm, "vllm")]
    [InlineData(SourceType.LlamaCpp, "llamacpp")]
    [InlineData(SourceType.Strata, "strata")]
    public void Matching_HasNoWarning(SourceType chosen, string reported) =>
        Assert.Null(EngineMismatch.Check(chosen, Reported(reported)));

    [Fact]
    public void Mismatch_NamesBothEnginesInUserFacingTerms()
    {
        var message = EngineMismatch.Check(SourceType.LlamaCpp, Reported("vllm"));
        Assert.NotNull(message);
        Assert.Contains("vLLM", message);
        Assert.Contains("llama.cpp", message);
    }

    /// <summary>S1.7: the C# half of engine-match understands strata with no code change --
    /// EngineMismatch.Check already compares reported.Name against chosen.ToStorage() for any
    /// engine. The supervisor half (engines.py accepting ENGINE=strata) is deliberately NOT
    /// here -- deferred to plan S4.2, because registering it today with no tracker and no
    /// served-name flag would make a half-working engine look configured. See this doc's S1.7.</summary>
    [Fact]
    public void StrataChosen_SupervisorReportsStrata_NoWarning() =>
        Assert.Null(EngineMismatch.Check(SourceType.Strata, Reported("strata")));

    [Fact]
    public void StrataChosen_SupervisorReportsVllm_Warns()
    {
        var message = EngineMismatch.Check(SourceType.Strata, Reported("vllm"));
        Assert.NotNull(message);
        Assert.Contains("vLLM", message);
        Assert.Contains("Strata", message);
    }

    [Fact]
    public void ASupervisorThatReportsNothing_IsAPreP2VllmSupervisor()
    {
        Assert.Null(EngineMismatch.Check(SourceType.Vllm, null));
        Assert.NotNull(EngineMismatch.Check(SourceType.LlamaCpp, null));
        Assert.NotNull(EngineMismatch.Check(SourceType.Strata, null));
    }

    [Fact]
    public void AnUnrecognisedReportedEngine_IsAMismatch_NotSilentlyAccepted()
    {
        var message = EngineMismatch.Check(SourceType.Vllm, Reported("ollama"));
        Assert.NotNull(message);
        Assert.Contains("ollama", message);
    }
}
