# ADR 001: Tool Exposure via MCP, CQRS Isolation, and Mandatory Human Approval

- **Status:** Accepted
- **Context:** A commerce agent with direct access to write commands can misinterpret an ambiguous instruction, suffer *prompt injection*, or apply out-of-margin discounts without traceability.

## Decision

1. **Standardization via Model Context Protocol (Official SDK):**
   All agent capabilities are declared in `CatalogMcpTools` using `[McpServerToolType]` and `[McpServerTool]`, with explicit metadata (`ReadOnly`, `Destructive`, `Idempotent`) and automatic JSON Schema generation.
2. **CQRS isolation between reads and writes:**
   Read queries (`FindIncompleteProductsQuery`, `GetCategorySummaryQuery`, `SearchCatalogQuery`) are invoked directly by read tools. Mutating commands (`CreateProductCommand`, `UpdateDescriptionCommand`, `AdjustPriceStockCommand`) are isolated in the application layer and require a previously approved `ActionProposal`.
3. **Human-in-the-Loop + Server-Side Authorization:**
   MCP tools with write intent (`propose_*`) only record a `PendingApproval` proposal. Only a `CatalogManager` authenticated via JWT in the same `organization_id` can approve execution.

## Alternatives Considered

- **Direct execution by the LLM with frontend-only confirmation:** Rejected because UI controls can be bypassed by direct API calls or session failures; authorization rules must live on the server.
- **Ad-hoc REST endpoints without MCP:** Rejected because it would couple tool definitions to a specific client, hindering interoperability with other MCP hosts.

## Consequences

- **Positive:** No silent mutations occur; complete audit trail by `AgentRunId`; deterministic testability of positive, cross-org (`403`), and adversarial scenarios.
- **Negative:** Modification workflows require an additional human review step before taking effect in the catalog.
