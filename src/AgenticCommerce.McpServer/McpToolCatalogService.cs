using System.ComponentModel;
using System.Reflection;
using AgenticCommerce.Application.Abstractions;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Server;

namespace AgenticCommerce.McpServer;

/// <summary>
/// Bridges official <see cref="McpServerTool"/> metadata/schemas with <see cref="Microsoft.Extensions.AI.AIFunction"/>.
/// </summary>
public sealed class McpToolCatalogService(CatalogMcpTools toolsInstance) : IMcpToolProvider
{
    public IReadOnlyList<AIFunction> GetAgentTools()
    {
        var result = new List<AIFunction>();
        foreach (var (method, attr) in GetToolMethods())
        {
            var description = method.GetCustomAttribute<DescriptionAttribute>()?.Description ?? attr.Title ?? method.Name;
            var fn = AIFunctionFactory.Create(
                method,
                toolsInstance,
                new AIFunctionFactoryOptions
                {
                    Name = attr.Name ?? method.Name,
                    Description = description
                });
            result.Add(fn);
        }

        return result;
    }

    public IReadOnlyList<McpToolDescriptor> GetToolDescriptors()
    {
        var descriptors = new List<McpToolDescriptor>();
        foreach (var (method, attr) in GetToolMethods())
        {
            var mcpTool = McpServerTool.Create(method, toolsInstance);
            var protocolTool = mcpTool.ProtocolTool;
            descriptors.Add(new McpToolDescriptor(
                protocolTool.Name,
                attr.Title ?? protocolTool.Name,
                protocolTool.Description ?? string.Empty,
                attr.ReadOnly,
                attr.Destructive,
                attr.Idempotent,
                protocolTool.InputSchema));
        }

        return descriptors;
    }

    private static IEnumerable<(MethodInfo Method, McpServerToolAttribute Attribute)> GetToolMethods()
    {
        return typeof(CatalogMcpTools)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Select(m => (Method: m, Attribute: m.GetCustomAttribute<McpServerToolAttribute>()))
            .Where(x => x.Attribute is not null)!
            .Select(x => (x.Method, x.Attribute!));
    }
}
