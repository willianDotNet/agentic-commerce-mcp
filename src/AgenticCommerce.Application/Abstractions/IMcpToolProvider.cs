using System.Text.Json;
using Microsoft.Extensions.AI;

namespace AgenticCommerce.Application.Abstractions;

public sealed record McpToolDescriptor(
    string Name,
    string Title,
    string Description,
    bool ReadOnly,
    bool Destructive,
    bool Idempotent,
    JsonElement InputSchema);

public interface IMcpToolProvider
{
    IReadOnlyList<AIFunction> GetAgentTools();
    IReadOnlyList<McpToolDescriptor> GetToolDescriptors();
}
