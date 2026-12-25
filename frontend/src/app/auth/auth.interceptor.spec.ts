import { HttpClient, HttpContext, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { vi } from 'vitest';
import { AUTHENTICATED_API_REQUEST, RETRIED_AFTER_REFRESH, SKIP_AUTH_REFRESH } from './auth-http-context';
import { authInterceptor } from './auth.interceptor';
import { AuthService } from './auth.service';

describe('authInterceptor', () => {
  let http: HttpClient;
  let httpTesting: HttpTestingController;
  let auth: AuthService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
      ],
    });
    http = TestBed.inject(HttpClient);
    httpTesting = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
  });

  afterEach(() => {
    httpTesting.verify();
  });

  it('triggers refresh and retries once when accessToken is initially null on an authenticated API request', async () => {
    const promise = firstValueFrom(
      http.get('/api/bookmarks', {
        context: new HttpContext().set(AUTHENTICATED_API_REQUEST, true),
      }),
    );

    const firstReq = httpTesting.expectOne('/api/bookmarks');
    expect(firstReq.request.headers.has('Authorization')).toBe(false);
    firstReq.flush({}, { status: 401, statusText: 'Unauthorized' });

    await Promise.resolve();
    const csrfReq = httpTesting.expectOne('/api/auth/csrf');
    csrfReq.flush({ requestToken: 'csrf-1' });

    await Promise.resolve();
    const refreshReq = httpTesting.expectOne('/api/auth/refresh');
    expect(refreshReq.request.headers.get('X-CSRF-TOKEN')).toBe('csrf-1');
    refreshReq.flush({
      accessToken: 'new-token',
      expiresIn: 900,
      user: { id: 'u1', fullName: 'User', email: 'u@example.test', roles: ['User'] },
    });

    await Promise.resolve();
    const retriedReq = httpTesting.expectOne('/api/bookmarks');
    expect(retriedReq.request.headers.get('Authorization')).toBe('Bearer new-token');
    expect(retriedReq.request.context.get(RETRIED_AFTER_REFRESH)).toBe(true);
    retriedReq.flush([]);

    await expect(promise).resolves.toEqual([]);
  });

  it('does not trigger refresh on 401 when SKIP_AUTH_REFRESH is true', async () => {
    const spy = vi.spyOn(auth, 'refreshAccessToken');
    const promise = firstValueFrom(
      http.get('/api/auth/me', {
        context: new HttpContext().set(AUTHENTICATED_API_REQUEST, true).set(SKIP_AUTH_REFRESH, true),
      }),
    );

    const req = httpTesting.expectOne('/api/auth/me');
    req.flush({}, { status: 401, statusText: 'Unauthorized' });

    await expect(promise).rejects.toMatchObject({ status: 401 });
    expect(spy).not.toHaveBeenCalled();
  });

  it('does not attach Bearer or refresh on cross-origin or /api-other requests', async () => {
    const spy = vi.spyOn(auth, 'refreshAccessToken');

    const p1 = firstValueFrom(
      http.get('https://other.example.test/api/bookmarks', {
        context: new HttpContext().set(AUTHENTICATED_API_REQUEST, true),
      }),
    );
    const r1 = httpTesting.expectOne('https://other.example.test/api/bookmarks');
    expect(r1.request.headers.has('Authorization')).toBe(false);
    r1.flush({}, { status: 401, statusText: 'Unauthorized' });
    await expect(p1).rejects.toMatchObject({ status: 401 });

    const p2 = firstValueFrom(
      http.get('/api-other/data', {
        context: new HttpContext().set(AUTHENTICATED_API_REQUEST, true),
      }),
    );
    const r2 = httpTesting.expectOne('/api-other/data');
    expect(r2.request.headers.has('Authorization')).toBe(false);
    r2.flush({});
    await expect(p2).resolves.toEqual({});

    expect(spy).not.toHaveBeenCalled();
  });
});
