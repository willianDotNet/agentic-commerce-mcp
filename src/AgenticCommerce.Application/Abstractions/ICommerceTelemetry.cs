using System.Diagnostics;

namespace AgenticCommerce.Application.Abstractions;

public interface ICommerceTelemetry
{
    Activity? StartAgentRunActivity(string runId, string organizationId, string provider);
    void RecordToolCall(string organizationId, string toolName, bool succeeded);
    void RecordProposalCreated(string organizationId, string proposalType);
    void RecordProposalApproved(string organizationId, string proposalType);
    void RecordProposalRejected(string organizationId, string proposalType);
    void RecordGuardrailBlock(string organizationId, string reasonCode);
    void RecordRunDuration(string organizationId, string provider, double elapsedMs);
}
