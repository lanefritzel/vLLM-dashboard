namespace Dashboard.Core.Models;

public enum SourceType
{
    Vllm,
    Ollama,
    Mock,
    LlamaCpp,
    Strata,
    Xenithium,
}

public static class SourceTypeExtensions
{
    public static string ToStorage(this SourceType type) => type switch
    {
        SourceType.Vllm => "vllm",
        SourceType.Ollama => "ollama",
        SourceType.Mock => "mock",
        SourceType.LlamaCpp => "llamacpp",
        SourceType.Strata => "strata",
        SourceType.Xenithium => "xenithium",
        _ => "vllm",
    };

    public static SourceType FromStorage(string? value)
    {
        var v = value?.Trim().ToLowerInvariant();
        return v switch
        {
            "ollama" => SourceType.Ollama,
            "mock" => SourceType.Mock,
            "llamacpp" => SourceType.LlamaCpp,
            "strata" => SourceType.Strata,
            "xenithium" => SourceType.Xenithium,
            _ => SourceType.Vllm,
        };
    }
}
