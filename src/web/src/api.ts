import type {
  ActionProposal,
  AgentAuditEntry,
  AgentStreamEvent,
  CategoryPricingSummary,
  DevPersona,
  GovernanceComparisonResponse,
  GovernancePolicy,
  McpToolDescriptor,
  ProductSummary,
  ProviderCapability
} from './types';

const API_BASE = import.meta.env.VITE_API_URL || '';

async function requestJson<T>(path: string, token?: string, init?: RequestInit): Promise<T> {
  const headers: Record<string, string> = {
    'Content-Type': 'application/json',
    ...(init?.headers as Record<string, string> | undefined)
  };
  if (token) {
    headers['Authorization'] = `Bearer ${token}`;
  }

  const response = await fetch(`${API_BASE}${path}`, {
    ...init,
    headers
  });

  if (!response.ok) {
    let errorMsg = `HTTP ${response.status}`;
    try {
      const errBody = (await response.json()) as { error?: string };
      if (errBody?.error) {
        errorMsg = `${response.status}: ${errBody.error}`;
      }
    } catch {
      // keep default HTTP status message
    }
    throw new Error(errorMsg);
  }

  return (await response.json()) as T;
}

export const api = {
  getPersonas: () => requestJson<DevPersona[]>('/api/auth/personas'),

  issueDevToken: (personaId: string) =>
    requestJson<{ accessToken: string; persona: DevPersona }>('/api/auth/dev-token', undefined, {
      method: 'POST',
      body: JSON.stringify({ personaId })
    }),

  getProviders: (token: string) => requestJson<ProviderCapability[]>('/api/agent/providers', token),
  getMcpTools: (token: string) => requestJson<McpToolDescriptor[]>('/api/mcp/tools', token),
  getCatalog: (token: string) => requestJson<ProductSummary[]>('/api/catalog', token),
  getCategories: (token: string) => requestJson<CategoryPricingSummary[]>('/api/catalog/categories', token),
  getProposals: (token: string) => requestJson<ActionProposal[]>('/api/proposals', token),
  getPolicy: (token: string) => requestJson<GovernancePolicy>('/api/governance/policy', token),
  getAudit: (token: string) => requestJson<AgentAuditEntry[]>('/api/audit?limit=50', token),

  approveProposal: (token: string, id: string, notes?: string) =>
    requestJson<{ proposal: ActionProposal }>(`/api/proposals/${id}/approve`, token, {
      method: 'POST',
      body: JSON.stringify({ notes })
    }),

  rejectProposal: (token: string, id: string, notes?: string) =>
    requestJson<ActionProposal>(`/api/proposals/${id}/reject`, token, {
      method: 'POST',
      body: JSON.stringify({ notes })
    }),

  compareGovernance: (token: string, sku: string, proposedPrice: number, reason?: string) =>
    requestJson<GovernanceComparisonResponse>('/api/governance/compare', token, {
      method: 'POST',
      body: JSON.stringify({ sku, proposedPrice, reason })
    }),

  async streamAgentRun(
    token: string,
    payload: { prompt: string; provider: string; maxToolCalls?: number },
    onEvent: (evt: AgentStreamEvent) => void
  ): Promise<void> {
    const response = await fetch(`${API_BASE}/api/agent/run-stream`, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        Authorization: `Bearer ${token}`
      },
      body: JSON.stringify(payload)
    });

    if (!response.ok || !response.body) {
      throw new Error(`Falha ao iniciar stream SSE (HTTP ${response.status}).`);
    }

    const reader = response.body.getReader();
    const decoder = new TextDecoder();
    let buffer = '';

    while (true) {
      const { value, done } = await reader.read();
      if (done) {
        break;
      }

      buffer += decoder.decode(value, { stream: true });
      const blocks = buffer.split('\n\n');
      buffer = blocks.pop() ?? '';

      for (const block of blocks) {
        const lines = block.split('\n');
        for (const line of lines) {
          if (line.startsWith('data:')) {
            const rawJson = line.slice(5).trim();
            if (rawJson) {
              const parsed = JSON.parse(rawJson) as AgentStreamEvent;
              onEvent(parsed);
            }
          }
        }
      }
    }
  }
};
