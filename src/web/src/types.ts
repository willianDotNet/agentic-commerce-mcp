export interface DevPersona {
  personaId: string;
  userId: string;
  displayName: string;
  organizationId: string;
  organizationName: string;
  role: string;
  scopes: string[];
}

export interface AgentStreamEvent {
  eventType: string;
  runId: string;
  timestampUtc: string;
  step: number;
  toolName?: string | null;
  data?: unknown;
  message?: string | null;
  isTerminal: boolean;
}

export interface ProductSummary {
  id: string;
  organizationId: string;
  sku: string;
  name: string;
  category: string;
  description?: string | null;
  price?: number | null;
  stockQuantity: number;
  brand?: string | null;
  imageUrl?: string | null;
  isActive: boolean;
  isIncomplete: boolean;
  missingFields: string[];
}

export interface CategoryPricingSummary {
  category: string;
  productCount: number;
  incompleteCount: number;
  totalStock: number;
  minPrice: number;
  maxPrice: number;
  averagePrice: number;
}

export interface ActionProposal {
  id: string;
  organizationId: string;
  type: string;
  status: 'PendingApproval' | 'Approved' | 'Rejected' | 'Executed' | 'Blocked';
  targetProductId?: string | null;
  targetSku?: string | null;
  summary: string;
  reason: string;
  payloadJson: string;
  currentPrice?: number | null;
  proposedPrice?: number | null;
  currentStock?: number | null;
  proposedStock?: number | null;
  requestedBy: string;
  requestedByRole: string;
  agentRunId?: string | null;
  reviewedBy?: string | null;
  reviewedAtUtc?: string | null;
  reviewNotes?: string | null;
  blockReason?: string | null;
  createdAtUtc: string;
  executedAtUtc?: string | null;
}

export interface AgentAuditEntry {
  id: string;
  organizationId: string;
  agentRunId: string;
  actor: string;
  actorRole: string;
  eventType: string;
  toolName?: string | null;
  actionDetail: string;
  outcome: string;
  timestampUtc: string;
}

export interface McpToolDescriptor {
  name: string;
  title: string;
  description: string;
  readOnly: boolean;
  destructive: boolean;
  idempotent: boolean;
  inputSchema: unknown;
}

export interface ProviderCapability {
  name: string;
  isConfigured: boolean;
  model: string;
  notes: string;
}

export interface GovernancePolicy {
  organizationId: string;
  allowedTools: string[];
  maxToolCallsPerRun: number;
  maxPriceDeltaPercent: number;
  maxStockDeltaUnits: number;
  allowDirectWriteExecution: boolean;
}

export interface GovernanceComparisonResponse {
  organizationId: string;
  sku: string;
  currentPrice?: number | null;
  proposedPrice: number;
  deltaPercent: number;
  policyMaxPriceDeltaPercent: number;
  directExecutionSimulation: {
    mode: string;
    mutatedCatalogDirectly: boolean;
    allowedByPolicy: boolean;
    outcome: string;
    explanation: string;
  };
  governedMcpCqrsFlow: {
    mode: string;
    mutatedCatalogDirectly: boolean;
    allowedByPolicy: boolean;
    outcome: string;
    explanation: string;
    createdProposal?: ActionProposal | null;
  };
}
