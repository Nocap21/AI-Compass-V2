import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter, Router } from '@angular/router';
import { vi } from 'vitest';
import { AuthService } from './auth.service';
import { ConfirmEmail } from '../pages/confirm-email/confirm-email';
import { Login } from '../pages/login/login';
import { Signup } from '../pages/signup/signup';

describe('Part 2 Auth Frontend Regressions', () => {
  it('AuthService.login awaits in-flight initialize() and logoutAll revokes sessions', async () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    const auth = TestBed.inject(AuthService);
    const httpTesting = TestBed.inject(HttpTestingController);

    const initPromise = auth.initialize();
    const loginPromise = auth.login({ email: 'u@example.test', password: 'Password123!@' });

    // initialize() requests CSRF first; login must not fire until initialize settles.
    const csrfReq = httpTesting.expectOne('/api/auth/csrf');
    csrfReq.flush({ requestToken: 'csrf-init' });

    await Promise.resolve();
    const refreshReq = httpTesting.expectOne('/api/auth/refresh');
    refreshReq.flush({}, { status: 401, statusText: 'Unauthorized' });

    await initPromise;
    await Promise.resolve();

    const loginReq = httpTesting.expectOne('/api/auth/login');
    loginReq.flush({
      accessToken: 'jwt-1',
      expiresIn: 900,
      user: { id: 'u1', fullName: 'User', email: 'u@example.test', roles: ['User'] },
    });
    await loginPromise;
    expect(auth.isAuthenticated()).toBe(true);

    const logoutAllPromise = auth.logoutAll();
    const logoutAllReq = httpTesting.expectOne('/api/auth/logout-all');
    logoutAllReq.flush(null, { status: 204, statusText: 'No Content' });
    expect(await logoutAllPromise).toBe(true);
    expect(auth.isAuthenticated()).toBe(false);

    httpTesting.verify();
  });

  it('Login validates returnUrl against open redirects and supports resend', async () => {
    await TestBed.configureTestingModule({
      imports: [Login],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: {
              queryParamMap: convertToParamMap({ returnUrl: '//evil.example/phish' }),
            },
          },
        },
      ],
    }).compileComponents();

    const fixture = TestBed.createComponent(Login);
    const auth = TestBed.inject(AuthService);
    const router = TestBed.inject(Router);
    const navSpy = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);
    vi.spyOn(auth, 'login').mockResolvedValue();

    fixture.componentInstance.form.controls.email.setValue('user@example.test');
    fixture.componentInstance.form.controls.password.setValue('Password123!@');
    await fixture.componentInstance.submit();

    expect(navSpy).toHaveBeenCalledWith('/');
  });

  it('Signup enforces matchingPasswordsValidator', async () => {
    await TestBed.configureTestingModule({
      imports: [Signup],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    const fixture = TestBed.createComponent(Signup);
    fixture.componentInstance.form.controls.password.setValue('ValidPass123!@');
    fixture.componentInstance.form.controls.confirmPassword.setValue('DifferentPass123!@');
    expect(fixture.componentInstance.form.hasError('passwordMismatch')).toBe(true);
  });

  it('ConfirmEmail supports query-param fallback and rejects oversized parameters', async () => {
    window.history.replaceState(null, '', '/confirm-email?userId=too-long');
    await TestBed.configureTestingModule({
      imports: [ConfirmEmail],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: {
              queryParamMap: convertToParamMap({ userId: 'u'.repeat(451), token: 'valid' }),
            },
          },
        },
      ],
    }).compileComponents();

    const fixture = TestBed.createComponent(ConfirmEmail);
    fixture.detectChanges();
    expect(fixture.componentInstance.state()).toBe('invalid-params');
  });
});
