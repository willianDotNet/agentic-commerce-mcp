namespace AgenticCommerce.Application.AI;

public static class AgentProviderNames
{
    public const string LocalDeterministic = "LocalDeterministic";
    public const string OpenAI = "OpenAI";
    public const string Anthropic = "Anthropic";
    public const string Ollama = "Ollama";
}

public sealed record AgentRunRequest(
    string Prompt,
    string Provider = AgentProviderNames.LocalDeterministic,
    int? MaxToolCalls = null);

public sealed record AgentStreamEvent(
    string EventType,
    string RunId,
    DateTimeOffset TimestampUtc,
    int Step,
    string? ToolName = null,
    object? Data = null,
    string? Message = null,
    bool IsTerminal = false);
