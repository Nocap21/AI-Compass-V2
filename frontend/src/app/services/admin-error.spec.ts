import { HttpErrorResponse } from '@angular/common/http';
import { extractAdminApiError } from './admin-error';

describe('extractAdminApiError', () => {
  it('extracts and flattens ValidationProblemDetails errors instead of generic title', () => {
    const error = new HttpErrorResponse({
      status: 400,
      error: {
        title: 'One or more validation errors occurred.',
        errors: {
          ScheduleIntervalMinutes: ['Schedule interval must be between 1 and 525600.'],
          BaseUrl: ['BaseUrl is required.'],
        },
      },
    });

    const result = extractAdminApiError(error, 'Fallback');
    expect(result).toContain('Schedule interval must be between 1 and 525600.');
    expect(result).toContain('BaseUrl is required.');
    expect(result).not.toContain('One or more validation errors occurred.');
  });

  it('returns a clear network error message for status 0', () => {
    const error = new HttpErrorResponse({ status: 0 });
    expect(extractAdminApiError(error, 'Fallback')).toContain('Network error');
  });

  it('returns safe messages for 401 and 403', () => {
    expect(extractAdminApiError(new HttpErrorResponse({ status: 401 }), 'Fallback')).toContain('session has expired');
    expect(extractAdminApiError(new HttpErrorResponse({ status: 403 }), 'Fallback')).toContain('permission');
  });

  it('preserves useful backend detail for 409 conflict and falls back safely', () => {
    const withDetail = new HttpErrorResponse({
      status: 409,
      error: { detail: 'An active acquisition job already exists for this source.' },
    });
    expect(extractAdminApiError(withDetail, 'Fallback')).toBe(
      'An active acquisition job already exists for this source.'
    );

    const withoutDetail = new HttpErrorResponse({ status: 409, error: {} });
    expect(extractAdminApiError(withoutDetail, 'Fallback')).toContain('conflict');
  });

  it('returns a safe generic message for 5xx responses without detail', () => {
    const serverError = new HttpErrorResponse({
      status: 500,
      error: { title: 'Internal Server Error' },
    });
    expect(extractAdminApiError(serverError, 'Fallback')).toBe('A server error occurred. Please try again.');
  });

  it('uses fallback for non-HttpErrorResponse values and empty payloads', () => {
    expect(extractAdminApiError(new Error('boom'), 'Fallback message')).toBe('Fallback message');
    expect(extractAdminApiError(new HttpErrorResponse({ status: 400, error: {} }), 'Fallback message')).toBe(
      'Fallback message'
    );
  });
});
