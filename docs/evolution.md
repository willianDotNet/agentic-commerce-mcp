# System Evolution — From MVP to Full Governance

## Phase 1 — MVP (Reads via MCP + SSE)

- Exposure of local catalog read queries (`find_incomplete_products`, `get_category_pricing`, `search_catalog`) via the official Model Context Protocol SDK.
- Orchestration via `Microsoft.Extensions.AI` (`IChatClient` + `UseFunctionInvocation`) with progressive responses via `text/event-stream` (SSE).
- Offline deterministic adapter (`LocalDeterministicChatClient`) enabling immediate demonstration without external API dependencies.

## Phase 2 — Evolution (Governed Writes, Security, and Observability)

- **CQRS + Human-in-the-Loop:** Introduction of `ActionProposal` (`CreateProduct`, `UpdateDescription`, `AdjustPrice`, `AdjustStock`) separating agent intent (`PendingApproval`) from transactional execution (`CreateProductCommand`, `UpdateDescriptionCommand`, `AdjustPriceStockCommand`).
- **Multi-Organization Authorization via JWT:** Segregation between `org-atlas` and `org-boreal` and roles (`CatalogManager`, `StoreOperator`, `Viewer`) validated on the backend.
- **Adversarial Guardrails & Budget:** *Prompt injection* detection, maximum price/stock delta validation, and per-run MCP call budget enforcement.
- **Architectural Comparison:** `/api/governance/compare` endpoint demonstrating in practice the difference between ungoverned direct execution and the approved MCP + CQRS flow.
- **Observability:** OpenTelemetry instrumentation (`ActivitySource` and `Meter` for tool calls, approvals, and guardrail blocks) and a persisted audit trail in `AgentAuditEntry`.
