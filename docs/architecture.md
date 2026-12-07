# Architecture — `agentic-commerce-mcp` (Atlas Retail Operations)

## Overview

The system implements an operational copilot for the fictional **Atlas Retail Operations** catalog, combining **Model Context Protocol (MCP)**, **Microsoft.Extensions.AI (`IChatClient`)**, **CQRS**, **Server-Sent Events (SSE)**, **multi-organization JWT**, and **OpenTelemetry**.

The core architectural rule is the **strict separation between reads and mutations**:
- **MCP Reads** (`find_incomplete_products`, `get_category_pricing`, `search_catalog`) execute CQRS queries directly within the authenticated organization's scope.
- **MCP Write Intents** (`propose_price_adjustment`, `propose_description_update`, `propose_new_product`) **never** modify the catalog directly: they only validate guardrails and create an `ActionProposal` record with status `PendingApproval`.
- **CQRS Write Commands** (`CreateProductCommand`, `UpdateDescriptionCommand`, `AdjustPriceStockCommand`) are only executed after explicit human approval by a user with the `CatalogManager` role belonging to the same `organization_id` in the JWT.

## Architecture Diagram (Components)

```mermaid
flowchart LR
    UI["React + TypeScript Console"] -->|"JWT + SSE /api/agent/run-stream"| API["AgenticCommerce.Api (.NET 10)"]
    UI -->|"Approve / Reject /api/proposals"| API
    MCPClient["External MCP Clients"] -->|"/mcp (HTTP Transport)"| MCP["AgenticCommerce.McpServer (Official SDK)"]
    API --> Orch["CommerceAgentOrchestrator (Microsoft.Extensions.AI)"]
    Orch -->|"IChatClient Adapters"| Providers["LocalDeterministic / OpenAI / Anthropic / Ollama"]
    Orch -->|"AIFunction + Budget & Guardrails"| MCP
    MCP -->|"Read Queries"| Queries["CQRS Queries (Read-Only)"]
    MCP -->|"Proposal-Only"| Proposals["ProposalWorkflowService"]
    API -->|"Approve (CatalogManager + Same Org)"| Proposals
    Proposals -->|"After Approval"| Commands["CQRS Write Commands"]
    Queries --> Infra["AgenticCommerce.Infrastructure (EF Core + PostgreSQL/InMemory + OTel)"]
    Commands --> Infra
    Proposals --> Infra
```

## Agentic Execution and Human Approval Flow

```mermaid
sequenceDiagram
    actor Op as StoreOperator (JWT org-atlas)
    participant API as AgenticCommerce.Api (SSE)
    participant Guard as ToolGovernancePolicy
    participant AI as IChatClient + UseFunctionInvocation
    participant MCP as CatalogMcpTools
    participant DB as CommerceDbContext
    actor Mgr as CatalogManager (JWT org-atlas)

    Op->>API: POST /api/agent/run-stream ("Propose adjusting ATL-KEY-001 to 359.90")
    API-->>Op: event: run_started
    API->>Guard: ValidatePrompt(prompt)
    Guard-->>API: Allowed
    API-->>Op: event: policy_checked (maxToolCalls=5, maxPriceDelta=25%)
    API->>AI: GetResponseAsync + Governed AIFunctions
    AI->>MCP: propose_price_adjustment("ATL-KEY-001", 359.90)
    MCP->>Guard: ValidatePriceDelta (10% <= 25%)
    MCP->>DB: Save ActionProposal (PendingApproval) + AuditEntry
    API-->>Op: event: proposal_created
    API-->>Op: event: tool_call_completed
    API-->>Op: event: message_delta / run_completed

    Note over DB: ATL-KEY-001 price remains R$ 399.90 until human review.

    Mgr->>API: POST /api/proposals/{id}/approve
    API->>DB: Verify Role=CatalogManager & org-atlas
    API->>DB: Execute AdjustPriceStockCommand -> Update Price + Proposal=Executed + Audit
    API-->>Mgr: 200 OK (Executed)
```
