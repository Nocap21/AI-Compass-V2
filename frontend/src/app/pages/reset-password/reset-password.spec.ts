import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ResetPassword } from './reset-password';

describe('ResetPassword', () => {
  let httpTesting: HttpTestingController;

  function setup(hash = '') {
    window.history.replaceState(null, '', `/reset-password${hash}`);
    TestBed.configureTestingModule({
      imports: [ResetPassword],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    });
    httpTesting = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(ResetPassword);
    fixture.detectChanges();
    return fixture;
  }

  afterEach(() => {
    httpTesting.verify();
  });

  it('marks link invalid when fragment parameters are missing', () => {
    const fixture = setup('');
    expect(fixture.componentInstance.state()).toBe('invalid-link');
  });

  it('extracts hash token, enforces password matching, and submits reset-password', async () => {
    const fixture = setup('#userId=user-1&token=reset-token-1');
    expect(fixture.componentInstance.state()).toBe('ready');

    fixture.componentInstance.form.controls.newPassword.setValue('ValidPass123!@');
    fixture.componentInstance.form.controls.confirmPassword.setValue('Different123!@');
    expect(fixture.componentInstance.form.hasError('passwordMismatch')).toBe(true);

    fixture.componentInstance.form.controls.confirmPassword.setValue('ValidPass123!@');
    const submitPromise = fixture.componentInstance.submit();

    const req = httpTesting.expectOne('/api/auth/reset-password');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({
      userId: 'user-1',
      token: 'reset-token-1',
      newPassword: 'ValidPass123!@',
    });
    req.flush({ message: 'Password reset completed.' });

    await submitPromise;
    expect(fixture.componentInstance.state()).toBe('success');
  });

  it('transitions to invalid-link on 400 invalid/expired token error', async () => {
    const fixture = setup('#userId=user-1&token=expired-token');
    fixture.componentInstance.form.controls.newPassword.setValue('ValidPass123!@');
    fixture.componentInstance.form.controls.confirmPassword.setValue('ValidPass123!@');

    const submitPromise = fixture.componentInstance.submit();
    const req = httpTesting.expectOne('/api/auth/reset-password');
    req.flush({ title: 'Password reset could not be completed' }, { status: 400, statusText: 'Bad Request' });

    await submitPromise;
    expect(fixture.componentInstance.state()).toBe('invalid-link');
  });
});
