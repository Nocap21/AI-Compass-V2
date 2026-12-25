import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ForgotPassword } from './forgot-password';

describe('ForgotPassword', () => {
  let fixture: ComponentFixture<ForgotPassword>;
  let httpTesting: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ForgotPassword],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    fixture = TestBed.createComponent(ForgotPassword);
    httpTesting = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
  });

  afterEach(() => {
    httpTesting.verify();
  });

  it('submits email and displays uniform accepted message', async () => {
    fixture.componentInstance.form.controls.email.setValue('user@example.test');
    const submitPromise = fixture.componentInstance.submit();

    const req = httpTesting.expectOne('/api/auth/forgot-password');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ email: 'user@example.test' });
    req.flush({ message: 'If the account exists and is eligible, password reset instructions will be sent.' });

    await submitPromise;
    fixture.detectChanges();

    expect(fixture.componentInstance.success()).toContain('If the account exists');
    expect(fixture.componentInstance.error()).toBeNull();
  });

  it('shows rate-limit message on 429 response', async () => {
    fixture.componentInstance.form.controls.email.setValue('user@example.test');
    const submitPromise = fixture.componentInstance.submit();

    const req = httpTesting.expectOne('/api/auth/forgot-password');
    req.flush({}, { status: 429, statusText: 'Too Many Requests' });

    await submitPromise;
    expect(fixture.componentInstance.error()).toContain('Too many password reset requests');
  });
});
