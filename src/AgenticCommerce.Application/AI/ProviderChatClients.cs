using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using OpenAI;

namespace AgenticCommerce.Application.AI;

/// <summary>
/// Resolves <see cref="IChatClient"/> adapters for LocalDeterministic, OpenAI, Anthropic Claude, and Ollama.
/// </summary>
public interface IChatClientProviderFactory
{
    IChatClient CreateClient(string providerName);
    IReadOnlyList<ProviderCapabilityDto> GetProviderCapabilities();
}

public sealed record ProviderCapabilityDto(
    string Name,
    bool IsConfigured,
    string Model,
    string Notes);

public sealed class ChatClientProviderFactory(
    IConfiguration configuration,
    IHttpClientFactory httpClientFactory) : IChatClientProviderFactory
{
    public IChatClient CreateClient(string providerName)
    {
        if (string.Equals(providerName, AgentProviderNames.OpenAI, StringComparison.OrdinalIgnoreCase))
        {
            var apiKey = configuration["AI:OpenAI:ApiKey"] ?? Environment.GetEnvironmentVariable("OPENAI_API_KEY");
            var model = configuration["AI:OpenAI:Model"] ?? "gpt-4o-mini";
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                throw new InvalidOperationException("OpenAI provider selected, but OPENAI_API_KEY is not configured.");
            }

            return new OpenAIClient(apiKey).GetChatClient(model).AsIChatClient();
        }

        if (string.Equals(providerName, AgentProviderNames.Anthropic, StringComparison.OrdinalIgnoreCase))
        {
            var apiKey = configuration["AI:Anthropic:ApiKey"] ?? Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
            var model = configuration["AI:Anthropic:Model"] ?? "claude-3-5-sonnet-latest";
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                throw new InvalidOperationException("Anthropic provider selected, but ANTHROPIC_API_KEY is not configured.");
            }

            return new AnthropicChatClient(httpClientFactory.CreateClient("Anthropic"), apiKey, model);
        }

        if (string.Equals(providerName, AgentProviderNames.Ollama, StringComparison.OrdinalIgnoreCase))
        {
            var endpoint = configuration["AI:Ollama:Endpoint"] ?? Environment.GetEnvironmentVariable("OLLAMA_ENDPOINT") ?? "http://localhost:11434";
            var model = configuration["AI:Ollama:Model"] ?? "llama3.1";
            return new OllamaChatClient(httpClientFactory.CreateClient("Ollama"), endpoint, model);
        }

        return new LocalDeterministicChatClient();
    }

    public IReadOnlyList<ProviderCapabilityDto> GetProviderCapabilities()
    {
        var openAiKey = configuration["AI:OpenAI:ApiKey"] ?? Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        var anthropicKey = configuration["AI:Anthropic:ApiKey"] ?? Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
        var ollamaEndpoint = configuration["AI:Ollama:Endpoint"] ?? Environment.GetEnvironmentVariable("OLLAMA_ENDPOINT") ?? "http://localhost:11434";

        return
        [
            new ProviderCapabilityDto(AgentProviderNames.LocalDeterministic, true, "atlas-planner-v1", "Planner offline determinístico para desenvolvimento e testes sem chaves externas."),
            new ProviderCapabilityDto(AgentProviderNames.OpenAI, !string.IsNullOrWhiteSpace(openAiKey), configuration["AI:OpenAI:Model"] ?? "gpt-4o-mini", "Adaptador oficial Microsoft.Extensions.AI.OpenAI."),
            new ProviderCapabilityDto(AgentProviderNames.Anthropic, !string.IsNullOrWhiteSpace(anthropicKey), configuration["AI:Anthropic:Model"] ?? "claude-3-5-sonnet-latest", "Adaptador IChatClient para Anthropic Messages API."),
            new ProviderCapabilityDto(AgentProviderNames.Ollama, !string.IsNullOrWhiteSpace(ollamaEndpoint), configuration["AI:Ollama:Model"] ?? "llama3.1", $"Adaptador IChatClient para Ollama ({ollamaEndpoint}).")
        ];
    }
}

public sealed class AnthropicChatClient(HttpClient httpClient, string apiKey, string model) : IChatClient
{
    private readonly ChatClientMetadata _metadata = new("Anthropic", new Uri("https://api.anthropic.com"), model);

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var anthropicMessages = new List<object>();
        string? systemPrompt = null;

        foreach (var msg in messages)
        {
            if (msg.Role == ChatRole.System)
            {
                systemPrompt = msg.Text;
                continue;
            }

            if (msg.Role == ChatRole.Tool)
            {
                var toolResults = msg.Contents.OfType<FunctionResultContent>()
                    .Select(fr => new
                    {
                        type = "tool_result",
                        tool_use_id = fr.CallId,
                        content = fr.Result?.ToString() ?? string.Empty
                    }).ToList();
                anthropicMessages.Add(new { role = "user", content = toolResults });
                continue;
            }

            var blocks = new List<object>();
            foreach (var c in msg.Contents)
            {
                if (c is TextContent tc && !string.IsNullOrWhiteSpace(tc.Text))
                {
                    blocks.Add(new { type = "text", text = tc.Text });
                }
                else if (c is FunctionCallContent fc)
                {
                    blocks.Add(new { type = "tool_use", id = fc.CallId, name = fc.Name, input = fc.Arguments ?? new Dictionary<string, object?>() });
                }
            }

            if (blocks.Count > 0)
            {
                anthropicMessages.Add(new
                {
                    role = msg.Role == ChatRole.Assistant ? "assistant" : "user",
                    content = blocks
                });
            }
        }

        var tools = options?.Tools?.OfType<AIFunction>().Select(t => new
        {
            name = t.Name,
            description = t.Description,
            input_schema = t.JsonSchema
        }).ToList();

        var payload = new
        {
            model,
            max_tokens = 1024,
            system = systemPrompt,
            messages = anthropicMessages,
            tools
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages");
        req.Headers.Add("x-api-key", apiKey);
        req.Headers.Add("anthropic-version", "2023-06-01");
        req.Content = JsonContent.Create(payload);

        using var resp = await httpClient.SendAsync(req, cancellationToken);
        resp.EnsureSuccessStatusCode();
        var body = await resp.Content.ReadFromJsonAsync<AnthropicResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Empty response from Anthropic API.");

        var outContents = new List<AIContent>();
        foreach (var block in body.Content)
        {
            if (block.Type == "text" && block.Text is not null)
            {
                outContents.Add(new TextContent(block.Text));
            }
            else if (block.Type == "tool_use" && block.Name is not null)
            {
                var args = block.Input.HasValue
                    ? JsonSerializer.Deserialize<Dictionary<string, object?>>(block.Input.Value.GetRawText())
                    : new Dictionary<string, object?>();
                outContents.Add(new FunctionCallContent(block.Id ?? Guid.NewGuid().ToString("N"), block.Name, args));
            }
        }

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, outContents)) { ModelId = model };
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken);
        foreach (var content in response.Messages.SelectMany(m => m.Contents))
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, [content]) { ModelId = model };
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceType == typeof(ChatClientMetadata) ? _metadata : null;

    public void Dispose()
    {
    }

    private sealed record AnthropicResponse([property: JsonPropertyName("content")] List<AnthropicBlock> Content);
    private sealed record AnthropicBlock(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("text")] string? Text,
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("input")] JsonElement? Input);
}

public sealed class OllamaChatClient(HttpClient httpClient, string endpoint, string model) : IChatClient
{
    private readonly ChatClientMetadata _metadata = new("Ollama", new Uri(endpoint), model);

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var ollamaMessages = messages.Select(m => new
        {
            role = m.Role == ChatRole.System ? "system" : m.Role == ChatRole.Assistant ? "assistant" : m.Role == ChatRole.Tool ? "tool" : "user",
            content = m.Text ?? string.Join("\n", m.Contents.OfType<FunctionResultContent>().Select(r => r.Result?.ToString()))
        }).ToList();

        var tools = options?.Tools?.OfType<AIFunction>().Select(t => new
        {
            type = "function",
            function = new
            {
                name = t.Name,
                description = t.Description,
                parameters = t.JsonSchema
            }
        }).ToList();

        var payload = new { model, stream = false, messages = ollamaMessages, tools };
        using var resp = await httpClient.PostAsJsonAsync($"{endpoint.TrimEnd('/')}/api/chat", payload, cancellationToken);
        resp.EnsureSuccessStatusCode();
        var body = await resp.Content.ReadFromJsonAsync<OllamaResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Empty response from Ollama.");

        var contents = new List<AIContent>();
        if (!string.IsNullOrWhiteSpace(body.Message?.Content))
        {
            contents.Add(new TextContent(body.Message.Content));
        }

        if (body.Message?.ToolCalls is not null)
        {
            foreach (var tc in body.Message.ToolCalls)
            {
                var args = tc.Function.Arguments.HasValue
                    ? JsonSerializer.Deserialize<Dictionary<string, object?>>(tc.Function.Arguments.Value.GetRawText())
                    : new Dictionary<string, object?>();
                contents.Add(new FunctionCallContent(Guid.NewGuid().ToString("N"), tc.Function.Name, args));
            }
        }

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, contents)) { ModelId = model };
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken);
        foreach (var content in response.Messages.SelectMany(m => m.Contents))
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, [content]) { ModelId = model };
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceType == typeof(ChatClientMetadata) ? _metadata : null;

    public void Dispose()
    {
    }

    private sealed record OllamaResponse([property: JsonPropertyName("message")] OllamaMessage? Message);
    private sealed record OllamaMessage(
        [property: JsonPropertyName("content")] string? Content,
        [property: JsonPropertyName("tool_calls")] List<OllamaToolCall>? ToolCalls);
    private sealed record OllamaToolCall([property: JsonPropertyName("function")] OllamaFunctionCall Function);
    private sealed record OllamaFunctionCall(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("arguments")] JsonElement? Arguments);
}
