# Trade-offs, Limits, and Security

## Architectural Trade-offs

| Decision | Benefit | Cost / Limitation |
|---|---|---|
| `PendingApproval` proposals instead of direct writes | Prevents accidental price, description, or SKU changes | Adds human operational latency before taking effect |
| `LocalDeterministicChatClient` as the default adapter | 100% reproducible execution and automated tests without paid keys | Deterministic rule-based planning; complex free-form language requires OpenAI, Anthropic, or Ollama |
| EF Core with PostgreSQL and InMemory fallback | Runs locally with zero dependencies or with real Postgres in Docker | InMemory provider does not enforce real PostgreSQL transactional concurrency constraints |
| Per-run budget (`MaxToolCallsPerRun`) | Prevents infinite *tool calling* loops and cost/latency explosions | Very broad queries must be segmented or have their budget adjusted per organization |

## Implemented Security Controls

1. **Multi-Organization Isolation (`organization_id`):** All CQRS queries, MCP tools, approvals, and audits filter by the tenant extracted from the server-validated JWT.
2. **Server-Side RBAC:** `Viewer` cannot create proposals or approve; `StoreOperator` creates proposals but receives `403 Forbidden` when attempting to approve; `CatalogManager` approves only proposals from its own organization.
3. **Adversarial Guardrails (`ToolGovernancePolicy`):**
   - Blocks *prompt injection* patterns and approval *bypass* attempts.
   - Blocks cross-organization references (`org-boreal` inside an `org-atlas` context).
   - Enforces maximum percentage price delta (`MaxPriceDeltaPercent = 25%`) and stock delta (`MaxStockDeltaUnits = 200`).
   - Enforces a hard limit on tool calls per execution (`MaxToolCallsPerRun`).

## Declared Limitations

- All products, prices, brands, and organizations (**Atlas Retail Operations** and **Loja Boreal**) are entirely fictional.
- No real commercial operations (payment, ERP, or tax issuance) are executed.
- Tokens issued at `/api/auth/dev-token` are intended exclusively for local demonstration; in production, they must be replaced by an external OIDC/Keycloak provider.
