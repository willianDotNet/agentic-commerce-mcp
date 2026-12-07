# `agentic-commerce-mcp` — Atlas Retail Operations

> Operational catalog copilot built on **Model Context Protocol (MCP)**, **Microsoft.Extensions.AI**, **CQRS**, **SSE**, and **explicit human approval**. All products, prices, and organizations are fictional; no real commercial operations are executed.

## What the Project Does

An operator or manager at the fictional store **Atlas Retail Operations** submits natural-language requests such as:
- *"Find products with incomplete catalog entries"*
- *"Show the price summary for the Electronics category"*
- *"Propose a price change for ATL-KEY-001 to R$ 359.90"*
- *"Propose a description update for product ATL-CAM-002"*

The agent translates these intents into structured **MCP** tool calls:
- **MVP (Read-Only):** safe, organization-isolated queries return incomplete items, category price statistics, and catalog searches with progressive feedback via **Server-Sent Events (SSE)**.
- **Evolution (Governed Writes & Security):** proposals to create a product, update a description, or adjust price/stock **never modify the catalog directly**. They create an `ActionProposal` (`PendingApproval`) that only executes the corresponding **CQRS** command after explicit approval by a `CatalogManager` from the same organization via **JWT**, under tool-budget guardrails, maximum price-delta limits, and *prompt injection* protection.

---

## Why This Project and These Technologies Were Chosen

This is the portfolio's flagship project: AI applied to concrete commercial tasks with bounded autonomy.

- **C# / .NET 10 (`AgenticCommerce.*`):** powers the domain core (`Product`, `ActionProposal`, `ToolGovernancePolicy`), strict validation, and low-latency streaming APIs.
- **Model Context Protocol — Official SDK (`ModelContextProtocol` / `ModelContextProtocol.AspNetCore`):** standardizes tool exposure in `CatalogMcpTools` (`[McpServerToolType]`, `[McpServerTool]`) with `ReadOnly`/`Destructive` metadata and automatic JSON Schema generation, as well as exposing the standard `/mcp` endpoint.
- **`Microsoft.Extensions.AI` (`IChatClient`, `ChatClientBuilder`, `UseFunctionInvocation`):** decouples the orchestrator from specific LLM providers. The project includes interchangeable adapters for **OpenAI**, **Anthropic Claude**, **Ollama**, and **`LocalDeterministic`** (an offline deterministic planner for running and testing locally without paid keys).
- **CQRS (`AgenticCommerce.Application/CQRS`):** isolates read queries (safe for direct invocation by MCP tools) from catalog-mutating commands (`CreateProductCommand`, `UpdateDescriptionCommand`, `AdjustPriceStockCommand`), which require a previously approved proposal.
- **Server-Sent Events (`text/event-stream`):** streams every step of operational reasoning in real time (`run_started`, `policy_checked`, `tool_call_started`, `proposal_created`, `guardrail_blocked`, `tool_call_completed`, `message_delta`, `run_completed`).
- **JWT + Server-Side Authorization (`JwtTokenService` + `HttpActorContextAccessor`):** enforces multi-organization isolation (`org-atlas` vs `org-boreal`) and role-based access control (`CatalogManager`, `StoreOperator`, `Viewer`), ensuring restrictions are not merely UI-level.
- **PostgreSQL + EF Core (`Npgsql.EntityFrameworkCore.PostgreSQL` + `InMemory` fallback):** persists the catalog, proposals, policies, and audit trail (`AgentAuditEntry`) in production/Docker with PostgreSQL while allowing zero-dependency execution in development and tests.
- **React + TypeScript (`src/web/`):** provides the operational console with a JWT persona switcher, live SSE viewer, human approval queue, *Direct Execution vs. Approved Flow* comparator, catalog health, and audit trail.
- **OpenTelemetry:** instruments spans (`ActivitySource`) and metrics (`agent.tool_calls`, `agent.proposals_created`, `agent.proposals_approved`, `agent.guardrail_blocks`, `agent.run_duration_ms`).

Comparing direct execution against the approved flow (`/api/governance/compare`) demonstrates architectural maturity, security, and reliability without reproducing a third-party product.

---

## Repository Structure

```text
agentic-commerce-mcp/
├── agentic-commerce-mcp.slnx
├── src/
│   ├── AgenticCommerce.Domain/          # Product, ActionProposal, AgentAuditEntry, ToolGovernancePolicy
│   ├── AgenticCommerce.Application/     # CQRS (Queries/Commands), ProposalWorkflowService, IChatClient adapters, Orchestrator
│   ├── AgenticCommerce.McpServer/       # [McpServerToolType] CatalogMcpTools, official ModelContextProtocol SDK
│   ├── AgenticCommerce.Infrastructure/  # EF Core (PostgreSQL/InMemory), Seeder, JWT, OpenTelemetry
│   ├── AgenticCommerce.Api/             # Minimal APIs (.NET 10), SSE streaming, /mcp, Dockerfile
│   └── web/                             # React + TypeScript + Vite console
├── tests/AgenticCommerce.Tests/         # xUnit suite (org isolation, 403, guardrails, CQRS, SSE)
├── docs/                                # architecture.md (Mermaid), adr/, trade-offs.md, evolution.md
├── samples/store-operations-seed.json   # Synthetic Atlas and Boreal catalog
├── docker-compose.yml                   # .NET 10 API + PostgreSQL 16
└── .github/workflows/ci.yml             # Automated build and tests (.NET + React)
```

---

## How to Run Locally (Step by Step)

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/) (`10.0.x`)
- [Node.js 20+](https://nodejs.org/) and `npm`
- *(Optional)* Docker / Docker Compose to run with PostgreSQL 16

### 1. Clone and configure environment variables (optional)

```bash
cp .env.example .env
```

> By default, the API uses `Database:Provider=InMemory` and the `LocalDeterministic` planner, requiring neither PostgreSQL nor OpenAI/Anthropic keys to run locally.

### 2. Run automated tests (Backend)

```bash
dotnet restore agentic-commerce-mcp.slnx
dotnet test agentic-commerce-mcp.slnx
```

### 3. Start the .NET 10 API (Port `5088`)

```bash
dotnet run --project src/AgenticCommerce.Api/AgenticCommerce.Api.csproj --urls http://localhost:5088
```

Main endpoints available:
- `GET /health` — health check
- `POST /api/agent/run-stream` and `GET /api/agent/stream` — agentic execution via SSE (`text/event-stream`)
- `GET /api/mcp/tools` and `/mcp` — tool catalog and official MCP SDK HTTP transport
- `GET /api/proposals`, `POST /api/proposals/{id}/approve`, `POST /api/proposals/{id}/reject`
- `POST /api/governance/compare` — *Direct Execution vs. Approved Flow* comparison
- `GET /api/audit` — audit trail

### 4. Start the React + TypeScript Operational Console (Port `5173`)

In another terminal:

```bash
cd src/web
npm install
npm run dev
```

Open `http://localhost:5173` in your browser. At the top of the screen, switch between JWT personas (`Ana Silva - CatalogManager@org-atlas`, `Lucas Ferreira - StoreOperator@org-atlas`, `Marina Costa - Viewer@org-atlas`, `Carlos Mendes - CatalogManager@org-boreal`) to test in real time:
1. MCP queries with live SSE streaming;
2. Creation of `PendingApproval` proposals without modifying the catalog;
3. Approval allowed only for `CatalogManager` of the same organization (and `403 Forbidden` for `Viewer`, `StoreOperator`, or another organization);
4. Blocking of *prompt injection* and discounts above `25%`.

### 5. Run with PostgreSQL via Docker Compose (Optional)

```bash
docker compose up --build
```

The API will be available at `http://localhost:5088` connected to PostgreSQL 16 at `localhost:5432`.

---

## Using External Providers (OpenAI / Anthropic / Ollama)

To test with real external models instead of `LocalDeterministic`, set one of the environment variables below before starting the API and select the corresponding provider in the console:
- `OPENAI_API_KEY` (default model `gpt-4o-mini`)
- `ANTHROPIC_API_KEY` (default model `claude-3-5-sonnet-latest`)
- `OLLAMA_ENDPOINT=http://localhost:11434` (default model `llama3.1`)
