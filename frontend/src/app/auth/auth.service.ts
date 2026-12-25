import { HttpClient, HttpContext, HttpHeaders } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import { firstValueFrom, Observable, of, throwError } from 'rxjs';
import { catchError, finalize, map, shareReplay, switchMap, tap } from 'rxjs/operators';
import { API_BASE_URL } from '../config/api.config';
import { AUTHENTICATED_API_REQUEST, SKIP_AUTH_REFRESH } from './auth-http-context';
import type {
  AuthenticatedUser,
  ConfirmEmailRequest,
  ConfirmEmailResponse,
  CsrfTokenResponse,
  CurrentUserResponse,
  ForgotPasswordRequest,
  LoginRequest,
  LoginResponse,
  RegisterRequest,
  RegistrationAcceptedResponse,
  ResendConfirmationRequest,
  ResetPasswordRequest,
  ResetPasswordResponse,
} from './auth.models';

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly accessToken = signal<string | null>(null);
  private csrfToken: string | null = null;
  private csrfRequest?: Observable<string>;
  private refreshRequest?: Observable<LoginResponse>;
  private initialization?: Promise<void>;

  readonly initialized = signal(false);
  readonly currentUser = signal<AuthenticatedUser | null>(null);
  readonly isAuthenticated = computed(() => this.accessToken() !== null && this.currentUser() !== null);

  async login(request: LoginRequest): Promise<void> {
    if (this.initialization && !this.initialized()) await this.initialization;
    const response = await firstValueFrom(this.http.post<LoginResponse>(this.endpoint('login'), request, {
      withCredentials: true,
    }));
    this.acceptLoginResponse(response);
    this.initialized.set(true);
  }

  async register(request: RegisterRequest): Promise<string> {
    const response = await firstValueFrom(this.http.post<RegistrationAcceptedResponse>(
      this.endpoint('register'), request, { withCredentials: true },
    ));
    return response.message;
  }

  async confirmEmail(request: ConfirmEmailRequest): Promise<string> {
    const response = await firstValueFrom(this.http.post<ConfirmEmailResponse>(
      this.endpoint('confirm-email'), request, { withCredentials: true },
    ));
    return response.message;
  }

  async resendConfirmation(request: ResendConfirmationRequest): Promise<string> {
    const response = await firstValueFrom(this.http.post<RegistrationAcceptedResponse>(
      this.endpoint('resend-confirmation'), request, { withCredentials: true },
    ));
    return response.message;
  }

  async requestPasswordReset(request: ForgotPasswordRequest): Promise<string> {
    const response = await firstValueFrom(this.http.post<RegistrationAcceptedResponse>(
      this.endpoint('forgot-password'), request, { withCredentials: true },
    ));
    return response.message;
  }

  async resetPassword(request: ResetPasswordRequest): Promise<string> {
    const response = await firstValueFrom(this.http.post<ResetPasswordResponse>(
      this.endpoint('reset-password'), request, { withCredentials: true },
    ));
    return response.message;
  }

  initialize(): Promise<void> {
    if (this.initialization) return this.initialization;

    this.initialized.set(false);
    this.initialization = (async () => {
      try {
        const refreshed = await firstValueFrom(this.refreshAccessToken());
        const user = await firstValueFrom(this.http.get<CurrentUserResponse>(this.endpoint('me'), {
          context: new HttpContext()
            .set(AUTHENTICATED_API_REQUEST, true)
            .set(SKIP_AUTH_REFRESH, true),
          withCredentials: true,
        }));
        this.currentUser.set({
          id: user.userId,
          email: user.email,
          roles: [...user.roles],
          fullName: refreshed.user.fullName,
        });
      } catch {
        this.clearSession();
      } finally {
        this.initialized.set(true);
      }
    })();

    return this.initialization;
  }

  refreshAccessToken(): Observable<LoginResponse> {
    if (this.refreshRequest) return this.refreshRequest;

    const request = this.getCsrfToken().pipe(
      switchMap((token) => this.http.post<LoginResponse>(this.endpoint('refresh'), {}, {
        headers: new HttpHeaders({ 'X-CSRF-TOKEN': token }),
        withCredentials: true,
      })),
      tap((response) => this.acceptLoginResponse(response)),
      catchError((error: unknown) => {
        this.clearSession();
        this.csrfToken = null;
        return throwError(() => error);
      }),
      finalize(() => { this.refreshRequest = undefined; }),
      shareReplay({ bufferSize: 1, refCount: false }),
    );
    this.refreshRequest = request;
    return request;
  }

  async logout(): Promise<boolean> {
    let serverConfirmed = false;
    try {
      const token = await firstValueFrom(this.getCsrfToken());
      await firstValueFrom(this.http.post<void>(this.endpoint('logout'), {}, {
        headers: new HttpHeaders({ 'X-CSRF-TOKEN': token }),
        withCredentials: true,
      }));
      serverConfirmed = true;
    } catch {
      // Local state is cleared below, but callers must not report server revocation as successful.
    } finally {
      this.clearSession();
      this.csrfToken = null;
      this.initialized.set(true);
    }
    return serverConfirmed;
  }

  async logoutAll(): Promise<boolean> {
    let serverConfirmed = false;
    try {
      await firstValueFrom(this.http.post<void>(
        this.endpoint('logout-all'),
        {},
        {
          withCredentials: true,
          context: new HttpContext().set(AUTHENTICATED_API_REQUEST, true),
        },
      ));
      serverConfirmed = true;
    } catch {
      serverConfirmed = false;
    } finally {
      this.clearSession();
      this.csrfToken = null;
      this.initialized.set(true);
    }
    return serverConfirmed;
  }

  accessTokenForAuthenticatedRequest(): string | null {
    return this.accessToken();
  }

  clearSession(): void {
    this.accessToken.set(null);
    this.currentUser.set(null);
  }

  private getCsrfToken(): Observable<string> {
    if (this.csrfToken) return of(this.csrfToken);
    if (this.csrfRequest) return this.csrfRequest;

    this.csrfRequest = this.http.get<CsrfTokenResponse>(this.endpoint('csrf'), { withCredentials: true }).pipe(
      map((response) => response.requestToken),
      tap((token) => { this.csrfToken = token; }),
      catchError((error: unknown) => {
        this.csrfRequest = undefined;
        return throwError(() => error);
      }),
      finalize(() => { this.csrfRequest = undefined; }),
      shareReplay({ bufferSize: 1, refCount: false }),
    );
    return this.csrfRequest;
  }

  private acceptLoginResponse(response: LoginResponse): void {
    this.accessToken.set(response.accessToken);
    this.currentUser.set({
      id: response.user.id,
      email: response.user.email,
      roles: [...response.user.roles],
      fullName: response.user.fullName,
    });
  }

  private endpoint(path: string): string {
    return `${API_BASE_URL}/auth/${path}`;
  }
}
