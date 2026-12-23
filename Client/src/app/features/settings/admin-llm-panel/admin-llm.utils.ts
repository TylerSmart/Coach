import type {
  CoachLlmWorkflow,
  LlmConnectionDto,
  LlmConnectionTestResultDto,
  LlmModelConfigurationDto,
  LlmModelProfileDto,
  LlmProvider,
} from '../../../core/models/coach.models';

/**
 * Filters discovered model names by every whitespace-separated word in the query (case-insensitive).
 * A blank query or one that exactly names a model returns the full list so switching remains easy.
 */
export function filterModels(
  models: readonly string[],
  query: string | null | undefined,
): string[] {
  const normalized = query?.trim().toLowerCase() ?? '';
  if (!normalized || models.some((model) => model.toLowerCase() === normalized)) {
    return [...models];
  }
  const terms = normalized.split(/\s+/);
  return models.filter((model) => {
    const name = model.toLowerCase();
    return terms.every((term) => name.includes(term));
  });
}

/** Default base URL for a provider when switching providers on a blank or default URL. */
export function defaultBaseUrlFor(provider: LlmProvider, currentUrl: string): string | null {
  const url = currentUrl.trim();
  if (provider === 'Ollama' && (url === '' || url.includes(':1234'))) {
    return 'http://localhost:11434';
  }
  if (provider === 'OpenAiCompatible' && (url === '' || url === 'http://localhost:11434')) {
    return 'http://localhost:1234/v1';
  }
  return null;
}

export function providerLabel(provider: LlmProvider): string {
  return provider === 'Ollama' ? 'Ollama' : 'OpenAI-compatible';
}

export const LLM_TIMEZONE_OPTIONS: readonly { value: string; label: string }[] = [
  { value: 'America/Los_Angeles', label: 'Pacific Time (PT) - Google AI Studio (Midnight PT)' },
  { value: 'UTC', label: 'Coordinated Universal Time (UTC) - Standard / OpenRouter' },
  { value: 'America/New_York', label: 'Eastern Time (ET)' },
  { value: 'America/Chicago', label: 'Central Time (CT)' },
  { value: 'America/Denver', label: 'Mountain Time (MT)' },
  { value: 'Europe/London', label: 'London / GMT' },
  { value: 'Europe/Paris', label: 'Central European Time (CET)' },
  { value: 'Asia/Tokyo', label: 'Tokyo / JST' },
  { value: 'Local', label: 'Local Server Time' },
];

export function failedTestResult(
  provider: LlmProvider,
  baseUrl: string,
  err: { error?: { detail?: string }; message?: string } | null | undefined,
): LlmConnectionTestResultDto {
  return {
    isReachable: false,
    provider,
    normalizedBaseUrl: baseUrl.trim(),
    latencyMs: 0,
    models: [],
    errorMessage: err?.error?.detail || err?.message || 'Connection test failed.',
  };
}

const WORKFLOW_ORDER: readonly CoachLlmWorkflow[] = ['Fast', 'Reasoning'];

export function formatWorkflowList(workflows: readonly CoachLlmWorkflow[] | undefined): string {
  if (!workflows || workflows.length === 0) {
    return '';
  }
  const unique = WORKFLOW_ORDER.filter((workflow) => workflows.includes(workflow));
  if (unique.length === 0) {
    return '';
  }
  if (unique.length === 1) {
    return `${unique[0]} workflow`;
  }
  return `${unique[0]} and ${unique[1]} workflows`;
}

export function buildDeleteConnectionConfirmMessage(
  connection: LlmConnectionDto,
  models: readonly LlmModelConfigurationDto[],
): string | null {
  const dependent = models.filter((m) => m.llmConnectionId === connection.id);
  const modelCount = Math.max(dependent.length, connection.modelConfigurationCount ?? 0);
  const workflowText = formatWorkflowList(dependent.flatMap((m) => m.assignedWorkflows ?? []));
  if (modelCount === 0 && !workflowText) {
    return null;
  }

  const modelPart = `${modelCount} saved ${modelCount === 1 ? 'model' : 'models'} and ${
    modelCount === 1 ? 'its' : 'their'
  } profiles`;
  if (workflowText) {
    return `Deleting "${connection.name}" will also delete ${modelPart}, and deselect them from the ${workflowText}. Continue?`;
  }
  return `Deleting "${connection.name}" will also delete ${modelPart}. Continue?`;
}

export function buildDeleteModelConfirmMessage(model: LlmModelConfigurationDto): string | null {
  const customProfileCount = Math.max(0, (model.profileCount ?? 1) - 1);
  const workflowText = formatWorkflowList(model.assignedWorkflows);
  if (customProfileCount === 0 && !workflowText) {
    return null;
  }

  const parts: string[] = [];
  if (customProfileCount > 0) {
    parts.push(
      `delete its ${customProfileCount} custom ${customProfileCount === 1 ? 'profile' : 'profiles'}`,
    );
  }
  if (workflowText) {
    parts.push(`deselect it from the ${workflowText}`);
  }
  return `Deleting "${model.displayName}" will also ${parts.join(' and ')}. Continue?`;
}

export function buildDeleteProfileConfirmMessage(profile: LlmModelProfileDto): string | null {
  const workflowText = formatWorkflowList(profile.assignedWorkflows);
  if (!workflowText) {
    return null;
  }
  return `Deleting "${profile.name}" will deselect it from the ${workflowText}. Continue?`;
}
