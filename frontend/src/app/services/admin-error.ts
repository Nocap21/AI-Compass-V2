import { HttpErrorResponse } from '@angular/common/http';

function extractValidationErrors(errors: unknown): string | null {
  if (!errors || typeof errors !== 'object') {
    return null;
  }

  const messages: string[] = [];
  for (const value of Object.values(errors as Record<string, unknown>)) {
    if (Array.isArray(value)) {
      for (const item of value) {
        if (typeof item === 'string' && item.trim()) {
          messages.push(item.trim());
        }
      }
    } else if (typeof value === 'string' && value.trim()) {
      messages.push(value.trim());
    }
  }

  return messages.length > 0 ? messages.join(' ') : null;
}

function readStringField(payload: Record<string, unknown>, key: string): string | null {
  const value = payload[key];
  return typeof value === 'string' && value.trim() ? value.trim() : null;
}

export function extractAdminApiError(error: unknown, fallback: string): string {
  if (!(error instanceof HttpErrorResponse)) {
    return fallback;
  }

  if (error.status === 0) {
    return 'Network error: unable to reach the server. Check your connection and try again.';
  }

  if (error.status === 401) {
    return 'Your session has expired. Please sign in again.';
  }

  if (error.status === 403) {
    return 'You do not have permission to perform this action.';
  }

  const payload =
    error.error && typeof error.error === 'object'
      ? (error.error as Record<string, unknown>)
      : null;
  const detail = payload ? readStringField(payload, 'detail') : null;
  const title = payload ? readStringField(payload, 'title') : null;

  if (error.status === 409) {
    return detail ?? 'A conflict occurred because the resource was modified or already exists.';
  }

  const validation = payload ? extractValidationErrors(payload['errors']) : null;
  if (validation) {
    return validation;
  }

  if (error.status >= 500) {
    return detail ?? 'A server error occurred. Please try again.';
  }

  return detail ?? title ?? fallback;
}
