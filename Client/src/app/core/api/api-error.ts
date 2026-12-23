import { HttpErrorResponse } from '@angular/common/http';

interface ProblemDetails {
  readonly detail?: string;
  readonly errors?: Readonly<Record<string, readonly string[]>>;
  readonly title?: string;
}

export function apiErrorMessage(error: unknown, fallback: string): string {
  if (!(error instanceof HttpErrorResponse) || !isProblemDetails(error.error)) {
    return fallback;
  }

  const entries = Object.entries(error.error.errors ?? {});
  const specificError = entries
    .filter(([key]) => key.toLowerCase() !== 'request')
    .flatMap(([, messages]) => messages)
    .find((message) => typeof message === 'string' && message.trim().length > 0);

  const anyValidationError =
    specificError ??
    entries
      .flatMap(([, messages]) => messages)
      .find((message) => typeof message === 'string' && message.trim().length > 0);

  const detail =
    typeof error.error.detail === 'string' && error.error.detail.trim().length > 0
      ? error.error.detail
      : undefined;
  const title =
    typeof error.error.title === 'string' && error.error.title.trim().length > 0
      ? error.error.title
      : undefined;

  return anyValidationError ?? detail ?? title ?? fallback;
}

function isProblemDetails(value: unknown): value is ProblemDetails {
  return typeof value === 'object' && value !== null;
}
