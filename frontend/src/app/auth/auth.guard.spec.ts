import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, provideRouter, Router, RouterStateSnapshot, UrlTree } from '@angular/router';
import { AuthService } from './auth.service';
import { adminGuard, authGuard } from './auth.guard';
import { routes } from '../app.routes';

describe('authGuard and public route configuration', () => {
  it('protects the admin route with its role guard while keeping discovery public', () => {
    const admin = routes.find((candidate) => candidate.path === 'admin');
    expect(admin?.canActivate).toContain(adminGuard);
    expect(admin?.canActivateChild).toContain(adminGuard);
    expect(admin?.children?.find((candidate) => candidate.path === 'tools')).toBeDefined();
    expect(admin?.children?.find((candidate) => candidate.path === 'categories')).toBeDefined();
    expect(admin?.children?.find((candidate) => candidate.path === 'review')).toBeDefined();
    expect(admin?.children?.find((candidate) => candidate.path === 'publication')).toBeDefined();
    const children = routes.find((candidate) => candidate.path === '')?.children ?? [];
    expect(children.find((candidate) => candidate.path === 'ai-tools')?.canActivate).toBeUndefined();
  });

  it('leaves existing discovery and authentication routes public', () => {
    const children = routes.find((candidate) => candidate.path === '')?.children ?? [];
    const publicPaths = ['', 'ai-tools', 'ai-tools/:slug', 'bookmarks', 'compare', 'login', 'signup'];
    for (const path of publicPaths) {
      const route = children.find((candidate) => candidate.path === path);
      expect(route).toBeDefined();
      expect(route?.canActivate).toBeUndefined();
    }
    expect(children.find((candidate) => candidate.path === 'preferences')).toBeUndefined();
    expect(children.find((candidate) => candidate.path === 'collections')).toBeUndefined();
    expect(children.find((candidate) => candidate.path === 'collections/:id')).toBeUndefined();
    expect(routes[routes.length - 1]).toEqual({ path: '**', redirectTo: '/' });
  });

  it('redirects /preferences and other unmatched routes to / while preserving valid routes and query params', async () => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter(routes),
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: AuthService,
          useValue: {
            initialize: () => Promise.resolve(),
            isAuthenticated: () => false,
            initialized: () => true,
            currentUser: () => null,
          },
        },
      ],
    });
    const router = TestBed.inject(Router);

    expect(await router.navigateByUrl('/preferences')).toBe(true);
    expect(router.url).toBe('/');

    expect(await router.navigateByUrl('/non-existent/path')).toBe(true);
    expect(router.url).toBe('/');

    expect(await router.navigateByUrl('/ai-tools?search=chatgpt')).toBe(true);
    expect(router.url).toBe('/ai-tools?search=chatgpt');

    expect(await router.navigateByUrl('/ai-tools/chatgpt')).toBe(true);
    expect(router.url).toBe('/ai-tools/chatgpt');

    expect(await router.navigateByUrl('/collections')).toBe(true);
    expect(router.url).toBe('/');

    expect(await router.navigateByUrl('/collections/1')).toBe(true);
    expect(router.url).toBe('/');
  });

  it('redirects an anonymous protected navigation to login with an internal return URL', async () => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: { initialize: () => Promise.resolve(), isAuthenticated: () => false } },
      ],
    });
    const guardResult = await TestBed.runInInjectionContext(() =>
      authGuard({} as ActivatedRouteSnapshot, { url: '/saved?view=recent' } as RouterStateSnapshot),
    );
    const router = TestBed.inject(Router);
    expect(guardResult).toBeInstanceOf(UrlTree);
    expect(router.serializeUrl(guardResult as UrlTree)).toBe('/login?returnUrl=%2Fsaved%3Fview%3Drecent');
  });

  it('allows a protected navigation after session restoration authenticates the user', async () => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: { initialize: () => Promise.resolve(), isAuthenticated: () => true } },
      ],
    });
    const guardResult = await TestBed.runInInjectionContext(() =>
      authGuard({} as ActivatedRouteSnapshot, { url: '/saved' } as RouterStateSnapshot),
    );
    expect(guardResult).toBe(true);
  });

  it('redirects anonymous admin visitors to login after session restoration', async () => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), { provide: AuthService, useValue: {
        initialize: () => Promise.resolve(), isAuthenticated: () => false, currentUser: () => null,
      } }],
    });
    const result = await TestBed.runInInjectionContext(() =>
      adminGuard({} as ActivatedRouteSnapshot, { url: '/admin' } as RouterStateSnapshot));
    expect(TestBed.inject(Router).serializeUrl(result as UrlTree)).toBe('/login?returnUrl=%2Fadmin');
  });

  it('denies a regular user and allows an admin', async () => {
    for (const [roles, expected] of [[['User'], '/'], [['Admin'], true]] as const) {
      TestBed.resetTestingModule();
      TestBed.configureTestingModule({ providers: [provideRouter([]), { provide: AuthService, useValue: {
        initialize: () => Promise.resolve(), isAuthenticated: () => true,
        currentUser: () => ({ id: 'u', email: 'u@example.test', roles }),
      } }] });
      const result = await TestBed.runInInjectionContext(() =>
        adminGuard({} as ActivatedRouteSnapshot, { url: '/admin' } as RouterStateSnapshot));
      if (expected === true) expect(result).toBe(true);
      else expect(TestBed.inject(Router).serializeUrl(result as UrlTree)).toBe(expected);
    }
  });
});
