import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { ConfirmEmail } from './confirm-email';

describe('ConfirmEmail', () => {
  beforeEach(() => {
    window.history.replaceState(null, '', '/confirm-email');
  });

  function setup(hash = '', queryParams: Record<string, string> = {}) {
    if (hash) {
      window.history.replaceState(null, '', `/confirm-email${hash}`);
    }
    TestBed.configureTestingModule({
      imports: [ConfirmEmail],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { queryParamMap: convertToParamMap(queryParams) } },
        },
      ],
    });
    const fixture = TestBed.createComponent(ConfirmEmail);
    const httpTesting = TestBed.inject(HttpTestingController);
    return { fixture, httpTesting };
  }

  it('confirms email from URL fragment parameters and clears fragment from history', async () => {
    const { fixture, httpTesting } = setup('#userId=user-123&token=abc%2Bdef%3D');
    fixture.detectChanges();

    const req = httpTesting.expectOne('/api/auth/confirm-email');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ userId: 'user-123', token: 'abc+def=' });
    req.flush({ message: 'Email confirmation completed.' });

    await new Promise((resolve) => setTimeout(resolve, 0));
    await fixture.whenStable();
    fixture.detectChanges();

    expect(fixture.componentInstance.state()).toBe('success');
    expect(window.location.hash).toBe('');
    expect(fixture.nativeElement.textContent).toContain('Email confirmation completed.');
    expect(fixture.nativeElement.querySelector('a[href="/login"]')).toBeTruthy();

    // Duplicate call guard prevents repeated submissions
    await fixture.componentInstance.verifyFromLocation();
    httpTesting.expectNone('/api/auth/confirm-email');
  });

  it('shows invalid-params state without calling API when parameters are missing', async () => {
    const { fixture, httpTesting } = setup('');
    fixture.detectChanges();

    httpTesting.expectNone('/api/auth/confirm-email');
    expect(fixture.componentInstance.state()).toBe('invalid-params');
    expect(fixture.nativeElement.textContent).toContain('missing required details');
  });

  it('shows rejected state on 400 response and supports resending confirmation', async () => {
    const { fixture, httpTesting } = setup('#userId=user-123&token=expired-token');
    fixture.detectChanges();

    const confirmReq = httpTesting.expectOne('/api/auth/confirm-email');
    confirmReq.flush({ title: 'Confirmation could not be completed' }, { status: 400, statusText: 'Bad Request' });

    await new Promise((resolve) => setTimeout(resolve, 0));
    await fixture.whenStable();
    fixture.detectChanges();

    expect(fixture.componentInstance.state()).toBe('rejected');
    expect(fixture.nativeElement.textContent).toContain('invalid, expired, or has already been used');

    fixture.componentInstance.resendForm.setValue({ email: 'ada@example.com' });
    const resendPromise = fixture.componentInstance.submitResend();
    const resendReq = httpTesting.expectOne('/api/auth/resend-confirmation');
    expect(resendReq.request.method).toBe('POST');
    expect(resendReq.request.body).toEqual({ email: 'ada@example.com' });
    resendReq.flush({ message: 'If the address can receive email, confirmation instructions will be sent.' });
    await resendPromise;

    expect(fixture.componentInstance.resendSuccess()).toContain('If the address can receive email');
  });

  it('handles 500 API failure safely without exposing internal details', async () => {
    const { fixture, httpTesting } = setup('#userId=user-123&token=some-token');
    fixture.detectChanges();

    const req = httpTesting.expectOne('/api/auth/confirm-email');
    req.flush('Internal stack trace', { status: 500, statusText: 'Server Error' });

    await new Promise((resolve) => setTimeout(resolve, 0));
    await fixture.whenStable();
    fixture.detectChanges();

    expect(fixture.componentInstance.state()).toBe('error');
    expect(fixture.nativeElement.textContent).toContain('could not verify your email right now');
    expect(fixture.nativeElement.textContent).not.toContain('stack trace');
  });

  it('shows rate-limit message on 429 during resend', async () => {
    const { fixture, httpTesting } = setup('');
    fixture.detectChanges();

    fixture.componentInstance.resendForm.setValue({ email: 'ada@example.com' });
    const resendPromise = fixture.componentInstance.submitResend();
    const req = httpTesting.expectOne('/api/auth/resend-confirmation');
    req.error(new ProgressEvent('error'), { status: 429, statusText: 'Too Many Requests' });
    await resendPromise;

    expect(fixture.componentInstance.resendError()).toContain('Too many confirmation requests');
    expect(new HttpErrorResponse({ status: 429 }).status).toBe(429);
  });
});
