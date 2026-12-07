namespace AgenticCommerce.Domain;

/// <summary>
/// Immutable audit trail entry for every agent run, tool call, proposal transition, and guardrail decision.
/// </summary>
public sealed class AgentAuditEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string OrganizationId { get; set; } = string.Empty;
    public string AgentRunId { get; set; } = string.Empty;
    public string Actor { get; set; } = string.Empty;
    public string ActorRole { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;
    public string? ToolName { get; set; }
    public string ActionDetail { get; set; } = string.Empty;
    public string Outcome { get; set; } = string.Empty;
    public string? CorrelationId { get; set; }
    public DateTimeOffset TimestampUtc { get; set; } = DateTimeOffset.UtcNow;
}
