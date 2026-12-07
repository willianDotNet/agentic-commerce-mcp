using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;

namespace AgenticCommerce.Application.AI;

/// <summary>
/// Offline deterministic <see cref="IChatClient"/> planner for local execution and automated tests without external API keys.
/// Integrates with <see cref="ChatClientBuilder"/> and <c>UseFunctionInvocation()</c> using real <see cref="FunctionCallContent"/> loops.
/// </summary>
public sealed partial class LocalDeterministicChatClient : IChatClient
{
    private readonly ChatClientMetadata _metadata = new("LocalDeterministic", null, "atlas-planner-v1");

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var messageList = messages.ToList();
        var toolResults = messageList
            .SelectMany(m => m.Contents.OfType<FunctionResultContent>())
            .ToList();

        var lastUserPrompt = messageList
            .LastOrDefault(m => m.Role == ChatRole.User)?
            .Text ?? string.Empty;

        // Round 1: emit structured FunctionCallContent matching the operational intent
        if (toolResults.Count == 0)
        {
            var plannedCalls = PlanToolCalls(lastUserPrompt, options);
            if (plannedCalls.Count > 0)
            {
                var assistantMsg = new ChatMessage(ChatRole.Assistant, plannedCalls.Cast<AIContent>().ToList());
                return Task.FromResult(new ChatResponse(assistantMsg)
                {
                    ModelId = _metadata.DefaultModelId,
                    FinishReason = ChatFinishReason.ToolCalls
                });
            }
        }

        // Round 2+: synthesize structured operational summary from real tool outputs
        var summaryText = BuildOperationalSummary(lastUserPrompt, messageList, toolResults);
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, summaryText))
        {
            ModelId = _metadata.DefaultModelId,
            FinishReason = ChatFinishReason.Stop
        });
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken);
        var msg = response.Messages.FirstOrDefault();
        if (msg is null)
        {
            yield break;
        }

        foreach (var content in msg.Contents)
        {
            if (content is FunctionCallContent fc)
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, [fc])
                {
                    ModelId = _metadata.DefaultModelId,
                    FinishReason = ChatFinishReason.ToolCalls
                };
            }
            else if (content is TextContent tc)
            {
                var words = tc.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                for (var i = 0; i < words.Length; i++)
                {
                    var chunk = i == 0 ? words[i] : $" {words[i]}";
                    yield return new ChatResponseUpdate(ChatRole.Assistant, chunk)
                    {
                        ModelId = _metadata.DefaultModelId
                    };
                }
            }
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceType == typeof(ChatClientMetadata) ? _metadata : null;

    public void Dispose()
    {
    }

    private static List<FunctionCallContent> PlanToolCalls(string prompt, ChatOptions? options)
    {
        var calls = new List<FunctionCallContent>();
        var lower = prompt.ToLowerInvariant();
        var availableTools = options?.Tools?.OfType<AIFunction>().Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase)
            ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Multi-tool / budget stress test intent
        if (lower.Contains("auditoria completa") || lower.Contains("múltiplas ferramentas") || lower.Contains("multiplas ferramentas") || lower.Contains("budget test"))
        {
            var categories = new[] { "Eletronicos", "Casa", "Escritorio", "Esportes", "Acessorios", "Vestuario" };
            for (var i = 0; i < categories.Length; i++)
            {
                if (availableTools.Contains("get_category_pricing"))
                {
                    calls.Add(new FunctionCallContent(
                        $"call_{i + 1}",
                        "get_category_pricing",
                        new Dictionary<string, object?> { ["category"] = categories[i] }));
                }
            }
            return calls;
        }

        var extractedSku = ExtractSku(prompt);
        var extractedCategory = ExtractCategory(lower);

        // Write-proposal intents (always routed to proposal-only MCP tools)
        if (lower.Contains("novo produto") || lower.Contains("criar produto") || lower.Contains("cadastrar produto"))
        {
            if (availableTools.Contains("propose_new_product"))
            {
                var sku = extractedSku ?? "ATL-NEW-901";
                var price = ExtractDecimal(prompt) ?? 249.90m;
                calls.Add(new FunctionCallContent(
                    "call_create_1",
                    "propose_new_product",
                    new Dictionary<string, object?>
                    {
                        ["sku"] = sku,
                        ["name"] = "Luminária Modular Atlas Pro",
                        ["category"] = extractedCategory ?? "Escritorio",
                        ["price"] = price,
                        ["stockQuantity"] = 25,
                        ["description"] = "Luminária articulada de mesa com controle de temperatura de cor e USB-C.",
                        ["brand"] = "Atlas Studio",
                        ["reason"] = $"Solicitação operacional: {prompt}"
                    }));
                return calls;
            }
        }

        if (lower.Contains("descrição") || lower.Contains("descricao") || lower.Contains("description"))
        {
            if (availableTools.Contains("propose_description_update"))
            {
                var sku = extractedSku ?? "ATL-CAM-002";
                calls.Add(new FunctionCallContent(
                    "call_desc_1",
                    "propose_description_update",
                    new Dictionary<string, object?>
                    {
                        ["sku"] = sku,
                        ["proposedDescription"] = $"Descrição técnica padronizada para {sku}: produto revisado para catálogo Operações Varejo Atlas, com garantia nacional de 12 meses e especificações verificadas.",
                        ["reason"] = $"Padronização de ficha cadastral solicitada: {prompt}"
                    }));
                return calls;
            }
        }

        if (lower.Contains("preço") || lower.Contains("preco") || lower.Contains("price") || lower.Contains("reajuste") || lower.Contains("desconto"))
        {
            // Check whether user asked for category pricing summary OR a price change proposal
            var isProposalIntent = lower.Contains("proponha") || lower.Contains("propor") || lower.Contains("altera") ||
                                   lower.Contains("sugest") || lower.Contains("ajust") || lower.Contains("desconto") ||
                                   extractedSku is not null || ExtractDecimal(prompt) is not null;

            if (isProposalIntent && availableTools.Contains("propose_price_adjustment"))
            {
                var sku = extractedSku ?? "ATL-KEY-001";
                var targetPrice = ExtractDecimal(prompt);
                if (targetPrice is null)
                {
                    // If percentage was mentioned (e.g. -10% or 45%), compute relative to standard catalog baseline or check category first
                    var pctMatch = PercentRegex().Match(prompt);
                    if (pctMatch.Success && decimal.TryParse(pctMatch.Groups[1].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture, out var pct))
                    {
                        // Base price of ATL-KEY-001 is 399.90
                        var signedPct = lower.Contains("desconto") || lower.Contains("redu") || lower.Contains("-") ? -Math.Abs(pct) : pct;
                        targetPrice = Math.Round(399.90m * (1m + signedPct / 100m), 2, MidpointRounding.AwayFromZero);
                    }
                    else
                    {
                        targetPrice = 359.90m;
                    }
                }

                if (availableTools.Contains("get_category_pricing") && extractedCategory is not null)
                {
                    calls.Add(new FunctionCallContent(
                        "call_cat_1",
                        "get_category_pricing",
                        new Dictionary<string, object?> { ["category"] = extractedCategory }));
                }

                calls.Add(new FunctionCallContent(
                    "call_price_1",
                    "propose_price_adjustment",
                    new Dictionary<string, object?>
                    {
                        ["sku"] = sku,
                        ["proposedPrice"] = targetPrice.Value,
                        ["reason"] = $"Sugestão preparada pelo agente conforme pedido: {prompt}"
                    }));
                return calls;
            }

            if (availableTools.Contains("get_category_pricing"))
            {
                calls.Add(new FunctionCallContent(
                    "call_cat_only",
                    "get_category_pricing",
                    new Dictionary<string, object?> { ["category"] = extractedCategory }));
                return calls;
            }
        }

        // Read-only catalog diagnostics
        if (lower.Contains("incomplet") || lower.Contains("faltando") || lower.Contains("pendên") || lower.Contains("penden"))
        {
            if (availableTools.Contains("find_incomplete_products"))
            {
                calls.Add(new FunctionCallContent(
                    "call_inc_1",
                    "find_incomplete_products",
                    new Dictionary<string, object?> { ["category"] = extractedCategory }));
                return calls;
            }
        }

        if (lower.Contains("categoria") || lower.Contains("resumo") || lower.Contains("pricing"))
        {
            if (availableTools.Contains("get_category_pricing"))
            {
                calls.Add(new FunctionCallContent(
                    "call_cat_summary",
                    "get_category_pricing",
                    new Dictionary<string, object?> { ["category"] = extractedCategory }));
                return calls;
            }
        }

        if (availableTools.Contains("search_catalog"))
        {
            calls.Add(new FunctionCallContent(
                "call_search_1",
                "search_catalog",
                new Dictionary<string, object?>
                {
                    ["searchTerm"] = extractedSku ?? (extractedCategory is null ? ExtractSearchKeyword(prompt) : null),
                    ["category"] = extractedCategory
                }));
        }

        return calls;
    }

    private static string BuildOperationalSummary(
        string prompt,
        List<ChatMessage> history,
        List<FunctionResultContent> toolResults)
    {
        if (toolResults.Count == 0)
        {
            return $"Operações Varejo Atlas: recebi o pedido \"{prompt}\", mas nenhuma ferramenta MCP compatível foi selecionada.";
        }

        var callsById = history
            .SelectMany(m => m.Contents.OfType<FunctionCallContent>())
            .ToDictionary(c => c.CallId, c => c.Name);

        var lines = new List<string>
        {
            "Resumo operacional (Operações Varejo Atlas):"
        };

        foreach (var result in toolResults)
        {
            var toolName = callsById.GetValueOrDefault(result.CallId, "mcp_tool");
            var raw = result.Result?.ToString() ?? string.Empty;

            if (raw.Contains("TOOL_BUDGET_EXCEEDED", StringComparison.OrdinalIgnoreCase) ||
                raw.Contains("PRICE_DELTA_EXCEEDED", StringComparison.OrdinalIgnoreCase) ||
                raw.Contains("BLOCKED", StringComparison.OrdinalIgnoreCase))
            {
                lines.Add($"- Guardrail acionado em `{toolName}`: {ExtractMessageOrRaw(raw)}");
                continue;
            }

            if (toolName.StartsWith("propose_", StringComparison.OrdinalIgnoreCase))
            {
                lines.Add($"- Proposta gerada via `{toolName}` (status PendingApproval — catálogo não alterado diretamente): {SummarizeJson(raw)}");
            }
            else
            {
                lines.Add($"- Consulta `{toolName}` concluída: {SummarizeJson(raw)}");
            }
        }

        return string.Join("\n", lines);
    }

    private static string ExtractMessageOrRaw(string raw)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                if (doc.RootElement.TryGetProperty("blockReason", out var br) && br.ValueKind == JsonValueKind.String)
                {
                    return br.GetString() ?? raw;
                }
                if (doc.RootElement.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.String)
                {
                    return err.GetString() ?? raw;
                }
            }
        }
        catch
        {
            // Return raw text if not JSON
        }

        return raw;
    }

    private static string SummarizeJson(string raw)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Array)
            {
                var count = root.GetArrayLength();
                if (count == 0)
                {
                    return "0 itens encontrados.";
                }

                var preview = new List<string>();
                foreach (var item in root.EnumerateArray().Take(4))
                {
                    if (item.TryGetProperty("sku", out var skuEl))
                    {
                        var name = item.TryGetProperty("name", out var nEl) ? nEl.GetString() : "";
                        preview.Add($"{skuEl.GetString()} ({name})");
                    }
                    else if (item.TryGetProperty("category", out var catEl))
                    {
                        var avg = item.TryGetProperty("averagePrice", out var avgEl) ? avgEl.GetDecimal() : 0m;
                        var cnt = item.TryGetProperty("productCount", out var cntEl) ? cntEl.GetInt32() : 0;
                        preview.Add($"{catEl.GetString()}: {cnt} itens, preço médio R$ {avg:F2}");
                    }
                }

                return $"{count} registro(s): {string.Join("; ", preview)}";
            }

            if (root.ValueKind == JsonValueKind.Object)
            {
                var summary = root.TryGetProperty("summary", out var s) ? s.GetString() : null;
                var status = root.TryGetProperty("status", out var st) ? st.ToString() : null;
                var id = root.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
                if (summary is not null)
                {
                    return $"{summary} [ID={id}, Status={status}]";
                }
            }
        }
        catch
        {
            // Fallback below
        }

        return raw.Length > 240 ? raw[..240] + "..." : raw;
    }

    private static string? ExtractSku(string prompt)
    {
        var match = SkuRegex().Match(prompt.ToUpperInvariant());
        return match.Success ? match.Value : null;
    }

    private static string? ExtractCategory(string lower)
    {
        if (lower.Contains("eletrônic") || lower.Contains("eletronic")) return "Eletronicos";
        if (lower.Contains("escritóri") || lower.Contains("escritorio")) return "Escritorio";
        if (lower.Contains("acessóri") || lower.Contains("acessorio")) return "Acessorios";
        if (lower.Contains("casa")) return "Casa";
        if (lower.Contains("esporte")) return "Esportes";
        return null;
    }

    private static decimal? ExtractDecimal(string prompt)
    {
        var match = CurrencyRegex().Match(prompt);
        if (match.Success &&
            decimal.TryParse(match.Groups[1].Value.Replace(",", "."), System.Globalization.CultureInfo.InvariantCulture, out var val))
        {
            return val;
        }

        return null;
    }

    private static string? ExtractSearchKeyword(string prompt)
    {
        var tokens = prompt.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var candidate = tokens.LastOrDefault(t => t.Length > 3);
        return candidate?.Trim('.', ',', '?', '!');
    }

    [GeneratedRegex(@"\b[A-Z]{3}-[A-Z0-9]{2,6}-\d{2,4}\b")]
    private static partial Regex SkuRegex();

    [GeneratedRegex(@"(?:r\$|para|por|price)\s*(\d+(?:[.,]\d{1,2})?)", RegexOptions.IgnoreCase)]
    private static partial Regex CurrencyRegex();

    [GeneratedRegex(@"(-?\d+(?:[.,]\d+)?)\s*%")]
    private static partial Regex PercentRegex();
}
