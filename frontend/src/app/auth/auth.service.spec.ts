import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpClient, HttpContext, HttpErrorResponse } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { API_BASE_URL } from '../config/api.config';
import { AUTHENTICATED_API_REQUEST } from './auth-http-context';
import { authInterceptor } from './auth.interceptor';
import type { LoginResponse } from './auth.models';
import { AuthService } from './auth.service';

describe('AuthService', () => {
  let auth: AuthService;
  let http: HttpClient;
  let requests: HttpTestingController;

  const loginResponse: LoginResponse = {
    accessToken: 'in-memory-access-token',
    expiresIn: 900,
    user: { id: 'user-1', fullName: 'Compass User', email: 'user@example.test', roles: ['User'] },
  };

  beforeEach(() => {
    localStorage.clear();
    sessionStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withInterceptors([authInterceptor])), provideHttpClientTesting()],
    });
    auth = TestBed.inject(AuthService);
    http = TestBed.inject(HttpClient);
    requests = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    requests.verify();
    expect(localStorage.length).toBe(0);
    expect(sessionStorage.length).toBe(0);
  });

  it('handles generic registration acceptance without creating a client session', async () => {
    const pending = auth.register({ fullName: 'Compass User', email: 'user@example.test', password: 'Aa1!validPass' });
    const request = requests.expectOne(`${API_BASE_URL}/auth/register`);
    expect(request.request.method).toBe('POST');
    expect(request.request.withCredentials).toBe(true);
    expect(request.request.body).toEqual({ fullName: 'Compass User', email: 'user@example.test', password: 'Aa1!validPass' });
    request.flush({ message: 'If the address can receive email, confirmation instructions will be sent.' }, { status: 202, statusText: 'Accepted' });

    expect(await pending).toContain('confirmation instructions');
    expect(auth.isAuthenticated()).toBe(false);
    expect(auth.currentUser()).toBeNull();
  });

  it('stores login access token and user only in application memory', async () => {
    const pending = auth.login({ email: 'user@example.test', password: 'correct-password' });
    const request = requests.expectOne(`${API_BASE_URL}/auth/login`);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ email: 'user@example.test', password: 'correct-password' });
    expect(request.request.withCredentials).toBe(true);
    request.flush(loginResponse);
    await pending;

    expect(auth.isAuthenticated()).toBe(true);
    expect(auth.currentUser()).toEqual({
      id: 'user-1', email: 'user@example.test', roles: ['User'], fullName: 'Compass User',
    });
    expect(auth.accessTokenForAuthenticatedRequest()).toBe(loginResponse.accessToken);
    expect(localStorage.length).toBe(0);
    expect(sessionStorage.length).toBe(0);
  });

  it('does not start refresh recursion for failed login requests', async () => {
    const pending = auth.login({ email: 'user@example.test', password: 'wrong-password' });
    requests.expectOne(`${API_BASE_URL}/auth/login`).flush(
      { title: 'Invalid credentials' }, { status: 401, statusText: 'Unauthorized' },
    );
    await expect(pending).rejects.toBeInstanceOf(HttpErrorResponse);
    requests.expectNone(`${API_BASE_URL}/auth/csrf`);
    expect(auth.isAuthenticated()).toBe(false);
  });

  it('restores a session through CSRF-protected refresh and /me', async () => {
    const initialized = auth.initialize();
    const csrf = requests.expectOne(`${API_BASE_URL}/auth/csrf`);
    expect(csrf.request.method).toBe('GET');
    expect(csrf.request.withCredentials).toBe(true);
    csrf.flush({ requestToken: 'csrf-request-token' });

    const refresh = requests.expectOne(`${API_BASE_URL}/auth/refresh`);
    expect(refresh.request.method).toBe('POST');
    expect(refresh.request.withCredentials).toBe(true);
    expect(refresh.request.headers.get('X-CSRF-TOKEN')).toBe('csrf-request-token');
    refresh.flush(loginResponse);
    await Promise.resolve();

    const me = requests.expectOne(`${API_BASE_URL}/auth/me`);
    expect(me.request.method).toBe('GET');
    expect(me.request.headers.get('Authorization')).toBe(`Bearer ${loginResponse.accessToken}`);
    expect(me.request.withCredentials).toBe(true);
    me.flush({ userId: 'user-1', email: 'user@example.test', roles: ['User'] });
    await initialized;

    expect(auth.initialized()).toBe(true);
    expect(auth.isAuthenticated()).toBe(true);
    expect(auth.currentUser()).toEqual({
      id: 'user-1', email: 'user@example.test', roles: ['User'], fullName: 'Compass User',
    });
  });

  it('resolves session restoration to anonymous state when refresh is unavailable', async () => {
    const initialized = auth.initialize();
    requests.expectOne(`${API_BASE_URL}/auth/csrf`).flush({ requestToken: 'csrf-request-token' });
    requests.expectOne(`${API_BASE_URL}/auth/refresh`).flush(
      { title: 'Unavailable' }, { status: 503, statusText: 'Unavailable' },
    );
    await initialized;
    expect(auth.initialized()).toBe(true);
    expect(auth.isAuthenticated()).toBe(false);
    expect(auth.currentUser()).toBeNull();
  });

  it('shares one refresh among concurrent protected requests and retries each once', async () => {
    const login = auth.login({ email: 'user@example.test', password: 'correct-password' });
    requests.expectOne(`${API_BASE_URL}/auth/login`).flush(loginResponse);
    await login;

    const context = new HttpContext().set(AUTHENTICATED_API_REQUEST, true);
    let responseCount = 0;
    http.get(`${API_BASE_URL}/auth/me`, { context }).subscribe(() => responseCount++);
    http.get(`${API_BASE_URL}/auth/me`, { context }).subscribe(() => responseCount++);
    const originals = requests.match(`${API_BASE_URL}/auth/me`);
    expect(originals).toHaveLength(2);
    for (const original of originals) {
      expect(original.request.headers.get('Authorization')).toBe(`Bearer ${loginResponse.accessToken}`);
      original.flush({}, { status: 401, statusText: 'Unauthorized' });
    }

    requests.expectOne(`${API_BASE_URL}/auth/csrf`).flush({ requestToken: 'csrf-request-token' });
    const refresh = requests.expectOne(`${API_BASE_URL}/auth/refresh`);
    refresh.flush({ ...loginResponse, accessToken: 'refreshed-access-token' });
    const retries = requests.match(`${API_BASE_URL}/auth/me`);
    expect(retries).toHaveLength(2);
    for (const retry of retries) {
      expect(retry.request.headers.get('Authorization')).toBe('Bearer refreshed-access-token');
      expect(retry.request.context.get(AUTHENTICATED_API_REQUEST)).toBe(true);
      retry.flush({ userId: 'user-1', email: 'user@example.test', roles: ['User'] });
    }
    expect(responseCount).toBe(2);
    expect(auth.accessTokenForAuthenticatedRequest()).toBe('refreshed-access-token');
  });

  it('clears memory authentication when refresh fails after a protected 401', async () => {
    const login = auth.login({ email: 'user@example.test', password: 'correct-password' });
    requests.expectOne(`${API_BASE_URL}/auth/login`).flush(loginResponse);
    await login;
    let observedError: unknown;
    http.get(`${API_BASE_URL}/auth/me`, {
      context: new HttpContext().set(AUTHENTICATED_API_REQUEST, true),
    }).subscribe({ error: (error: unknown) => { observedError = error; } });
    requests.expectOne(`${API_BASE_URL}/auth/me`).flush({}, { status: 401, statusText: 'Unauthorized' });
    requests.expectOne(`${API_BASE_URL}/auth/csrf`).flush({ requestToken: 'csrf-request-token' });
    requests.expectOne(`${API_BASE_URL}/auth/refresh`).flush(
      { title: 'Invalid session' }, { status: 401, statusText: 'Unauthorized' },
    );

    expect(observedError).toBeInstanceOf(HttpErrorResponse);
    expect(auth.isAuthenticated()).toBe(false);
    expect(auth.currentUser()).toBeNull();
  });

  it('clears cached CSRF token when refresh fails so subsequent auth requests fetch a new token', async () => {
    let firstError: unknown;
    auth.refreshAccessToken().subscribe({ error: (error: unknown) => { firstError = error; } });
    requests.expectOne(`${API_BASE_URL}/auth/csrf`).flush({ requestToken: 'stale-csrf-token' });
    const failedRefresh = requests.expectOne(`${API_BASE_URL}/auth/refresh`);
    expect(failedRefresh.request.headers.get('X-CSRF-TOKEN')).toBe('stale-csrf-token');
    failedRefresh.flush({ title: 'Request could not be validated' }, { status: 400, statusText: 'Bad Request' });
    expect(firstError).toBeInstanceOf(HttpErrorResponse);

    let secondResponse: unknown;
    auth.refreshAccessToken().subscribe((response) => { secondResponse = response; });
    requests.expectOne(`${API_BASE_URL}/auth/csrf`).flush({ requestToken: 'fresh-csrf-token' });
    const retryRefresh = requests.expectOne(`${API_BASE_URL}/auth/refresh`);
    expect(retryRefresh.request.headers.get('X-CSRF-TOKEN')).toBe('fresh-csrf-token');
    retryRefresh.flush(loginResponse);
    expect(secondResponse).toEqual(loginResponse);
    expect(auth.isAuthenticated()).toBe(true);
  });

  it('does not refresh again when the single retried protected request also returns 401', async () => {
    const login = auth.login({ email: 'user@example.test', password: 'correct-password' });
    requests.expectOne(`${API_BASE_URL}/auth/login`).flush(loginResponse);
    await login;
    let observedError: unknown;
    http.get(`${API_BASE_URL}/auth/me`, {
      context: new HttpContext().set(AUTHENTICATED_API_REQUEST, true),
    }).subscribe({ error: (error: unknown) => { observedError = error; } });

    requests.expectOne(`${API_BASE_URL}/auth/me`).flush({}, { status: 401, statusText: 'Unauthorized' });
    requests.expectOne(`${API_BASE_URL}/auth/csrf`).flush({ requestToken: 'csrf-request-token' });
    requests.expectOne(`${API_BASE_URL}/auth/refresh`).flush(loginResponse);
    requests.expectOne(`${API_BASE_URL}/auth/me`).flush({}, { status: 401, statusText: 'Unauthorized' });

    expect(observedError).toBeInstanceOf(HttpErrorResponse);
    requests.expectNone(`${API_BASE_URL}/auth/refresh`);
    expect(auth.isAuthenticated()).toBe(false);
  });

  it('sends CSRF-protected logout and clears local state', async () => {
    const login = auth.login({ email: 'user@example.test', password: 'correct-password' });
    requests.expectOne(`${API_BASE_URL}/auth/login`).flush(loginResponse);
    await login;

    const logout = auth.logout();
    requests.expectOne(`${API_BASE_URL}/auth/csrf`).flush({ requestToken: 'csrf-request-token' });
    await Promise.resolve();
    const request = requests.expectOne(`${API_BASE_URL}/auth/logout`);
    expect(request.request.method).toBe('POST');
    expect(request.request.withCredentials).toBe(true);
    expect(request.request.headers.get('X-CSRF-TOKEN')).toBe('csrf-request-token');
    request.flush(null, { status: 204, statusText: 'No Content' });

    expect(await logout).toBe(true);
    expect(auth.isAuthenticated()).toBe(false);
    expect(auth.currentUser()).toBeNull();
  });

  it('clears local state but does not claim server revocation when logout fails', async () => {
    const login = auth.login({ email: 'user@example.test', password: 'correct-password' });
    requests.expectOne(`${API_BASE_URL}/auth/login`).flush(loginResponse);
    await login;

    const logout = auth.logout();
    requests.expectOne(`${API_BASE_URL}/auth/csrf`).flush({ requestToken: 'csrf-request-token' });
    await Promise.resolve();
    requests.expectOne(`${API_BASE_URL}/auth/logout`).flush(
      { title: 'Unavailable' }, { status: 503, statusText: 'Unavailable' },
    );
    expect(await logout).toBe(false);
    expect(auth.isAuthenticated()).toBe(false);
  });

  it('keeps public API calls and external requests free of bearer tokens', async () => {
    const login = auth.login({ email: 'user@example.test', password: 'correct-password' });
    requests.expectOne(`${API_BASE_URL}/auth/login`).flush(loginResponse);
    await login;

    let publicError: unknown;
    http.get(`${API_BASE_URL}/tools`).subscribe({ error: (error: unknown) => { publicError = error; } });
    const catalog = requests.expectOne(`${API_BASE_URL}/tools`);
    expect(catalog.request.headers.has('Authorization')).toBe(false);
    catalog.flush({}, { status: 401, statusText: 'Unauthorized' });
    expect(publicError).toBeInstanceOf(HttpErrorResponse);
    expect(auth.isAuthenticated()).toBe(true);
    requests.expectNone(`${API_BASE_URL}/auth/csrf`);

    http.get('https://external.example.test/resource').subscribe();
    const external = requests.expectOne('https://external.example.test/resource');
    expect(external.request.headers.has('Authorization')).toBe(false);
    external.flush({ ok: true });
  });
});
