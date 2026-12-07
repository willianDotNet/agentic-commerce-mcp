using System.Diagnostics;
using System.Diagnostics.Metrics;
using AgenticCommerce.Application.Abstractions;

namespace AgenticCommerce.Infrastructure.Telemetry;

public sealed class CommerceTelemetry : ICommerceTelemetry, IDisposable
{
    public const string ServiceName = "AgenticCommerce.Mcp";

    public static readonly ActivitySource ActivitySource = new(ServiceName, "1.0.0");
    private readonly Meter _meter = new(ServiceName, "1.0.0");

    private readonly Counter<long> _toolCallsCounter;
    private readonly Counter<long> _proposalsCreatedCounter;
    private readonly Counter<long> _proposalsApprovedCounter;
    private readonly Counter<long> _proposalsRejectedCounter;
    private readonly Counter<long> _guardrailBlocksCounter;
    private readonly Histogram<double> _runDurationHistogram;

    public CommerceTelemetry()
    {
        _toolCallsCounter = _meter.CreateCounter<long>("agent.tool_calls", "calls", "Number of MCP tool calls executed.");
        _proposalsCreatedCounter = _meter.CreateCounter<long>("agent.proposals_created", "proposals", "Number of catalog action proposals created.");
        _proposalsApprovedCounter = _meter.CreateCounter<long>("agent.proposals_approved", "proposals", "Number of proposals approved and executed.");
        _proposalsRejectedCounter = _meter.CreateCounter<long>("agent.proposals_rejected", "proposals", "Number of proposals rejected.");
        _guardrailBlocksCounter = _meter.CreateCounter<long>("agent.guardrail_blocks", "blocks", "Number of requests or tool calls blocked by governance guardrails.");
        _runDurationHistogram = _meter.CreateHistogram<double>("agent.run_duration_ms", "ms", "Agent orchestration run duration in milliseconds.");
    }

    public Activity? StartAgentRunActivity(string runId, string organizationId, string provider)
    {
        var activity = ActivitySource.StartActivity("agent.run", ActivityKind.Server);
        activity?.SetTag("agent.run_id", runId);
        activity?.SetTag("organization.id", organizationId);
        activity?.SetTag("ai.provider", provider);
        return activity;
    }

    public void RecordToolCall(string organizationId, string toolName, bool succeeded)
    {
        _toolCallsCounter.Add(1,
            new KeyValuePair<string, object?>("organization.id", organizationId),
            new KeyValuePair<string, object?>("mcp.tool", toolName),
            new KeyValuePair<string, object?>("succeeded", succeeded));
    }

    public void RecordProposalCreated(string organizationId, string proposalType)
    {
        _proposalsCreatedCounter.Add(1,
            new KeyValuePair<string, object?>("organization.id", organizationId),
            new KeyValuePair<string, object?>("proposal.type", proposalType));
    }

    public void RecordProposalApproved(string organizationId, string proposalType)
    {
        _proposalsApprovedCounter.Add(1,
            new KeyValuePair<string, object?>("organization.id", organizationId),
            new KeyValuePair<string, object?>("proposal.type", proposalType));
    }

    public void RecordProposalRejected(string organizationId, string proposalType)
    {
        _proposalsRejectedCounter.Add(1,
            new KeyValuePair<string, object?>("organization.id", organizationId),
            new KeyValuePair<string, object?>("proposal.type", proposalType));
    }

    public void RecordGuardrailBlock(string organizationId, string reasonCode)
    {
        _guardrailBlocksCounter.Add(1,
            new KeyValuePair<string, object?>("organization.id", organizationId),
            new KeyValuePair<string, object?>("guardrail.code", reasonCode));
    }

    public void RecordRunDuration(string organizationId, string provider, double elapsedMs)
    {
        _runDurationHistogram.Record(elapsedMs,
            new KeyValuePair<string, object?>("organization.id", organizationId),
            new KeyValuePair<string, object?>("ai.provider", provider));
    }

    public void Dispose() => _meter.Dispose();
}
