import { DOCUMENT } from '@angular/common';
import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, switchMap, throwError } from 'rxjs';
import { API_BASE_URL } from '../config/api.config';
import { AUTHENTICATED_API_REQUEST, RETRIED_AFTER_REFRESH, SKIP_AUTH_REFRESH } from './auth-http-context';
import { AuthService } from './auth.service';

export const authInterceptor: HttpInterceptorFn = (request, next) => {
  const document = inject(DOCUMENT);
  if (!isApiRequest(request.url, document.location.origin)) return next(request);

  if (!request.context.get(AUTHENTICATED_API_REQUEST)) return next(request);

  const auth = inject(AuthService);
  const token = auth.accessTokenForAuthenticatedRequest();
  if (!token) return next(request);

  const authenticated = withBearer(request, token);
  return next(authenticated).pipe(catchError((error: unknown) => {
    if (!(error instanceof HttpErrorResponse) || error.status !== 401 ||
        request.context.get(SKIP_AUTH_REFRESH) || request.context.get(RETRIED_AFTER_REFRESH)) {
      return throwError(() => error);
    }

    return auth.refreshAccessToken().pipe(
      switchMap(() => {
        const refreshedToken = auth.accessTokenForAuthenticatedRequest();
        if (!refreshedToken) {
          auth.clearSession();
          return throwError(() => error);
        }
        const retried = withBearer(request.clone({
          context: request.context.set(RETRIED_AFTER_REFRESH, true),
        }), refreshedToken);
        return next(retried).pipe(catchError((retryError: unknown) => {
          if (retryError instanceof HttpErrorResponse && retryError.status === 401) auth.clearSession();
          return throwError(() => retryError);
        }));
      }),
      catchError((refreshError: unknown) => {
        auth.clearSession();
        return throwError(() => refreshError);
      }),
    );
  }));
};

function withBearer(request: Parameters<HttpInterceptorFn>[0], token: string) {
  return request.clone({ setHeaders: { Authorization: `Bearer ${token}` } });
}

function isApiRequest(requestUrl: string, pageOrigin: string): boolean {
  try {
    const apiBase = new URL(API_BASE_URL, pageOrigin);
    const target = new URL(requestUrl, pageOrigin);
    const basePath = apiBase.pathname.replace(/\/$/, '');
    return target.origin === apiBase.origin &&
      (target.pathname === basePath || target.pathname.startsWith(`${basePath}/`));
  } catch {
    return false;
  }
}
