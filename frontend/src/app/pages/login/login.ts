import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { AuthService } from '../../auth/auth.service';
import { BrandLogoComponent } from '../../components/brand-logo/brand-logo';

@Component({
  imports: [ReactiveFormsModule, RouterLink, BrandLogoComponent],
  selector: 'app-login',
  styleUrl: './login.scss',
  templateUrl: './login.html',
})
export class Login {
  private readonly formBuilder = inject(NonNullableFormBuilder);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  readonly loading = signal(false);
  readonly message = signal<string | null>(null);
  readonly showResend = signal(false);
  readonly resendLoading = signal(false);
  readonly resendSuccess = signal<string | null>(null);
  readonly resendError = signal<string | null>(null);
  readonly form = this.formBuilder.group({
    email: ['', [Validators.required, Validators.email, Validators.maxLength(256)]],
    password: ['', [Validators.required, Validators.maxLength(1024)]],
  });
  readonly resendForm = this.formBuilder.group({
    email: ['', [Validators.required, Validators.email, Validators.maxLength(256)]],
  });

  async submit(): Promise<void> {
    this.message.set(null);
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.loading.set(true);
    try {
      const { email, password } = this.form.getRawValue();
      await this.auth.login({ email: email.trim(), password });
      const requested = this.route.snapshot.queryParamMap.get('returnUrl');
      const destination = requested?.startsWith('/') && !requested.startsWith('//') ? requested : '/';
      await this.router.navigateByUrl(destination);
    } catch {
      this.message.set("We couldn't sign you in. Check your email and password. If you recently registered, confirm your email first.");
    } finally {
      this.loading.set(false);
    }
  }

  toggleResend(): void {
    const next = !this.showResend();
    this.showResend.set(next);
    this.resendSuccess.set(null);
    this.resendError.set(null);
    if (next && !this.resendForm.controls.email.value) {
      const currentEmail = this.form.controls.email.value.trim();
      if (currentEmail) this.resendForm.controls.email.setValue(currentEmail);
    }
  }

  async submitResend(): Promise<void> {
    this.resendSuccess.set(null);
    this.resendError.set(null);
    if (this.resendForm.invalid) {
      this.resendForm.markAllAsTouched();
      return;
    }

    this.resendLoading.set(true);
    try {
      const { email } = this.resendForm.getRawValue();
      this.resendSuccess.set(await this.auth.resendConfirmation({ email: email.trim() }));
      this.resendForm.reset();
    } catch (error: unknown) {
      if (error instanceof HttpErrorResponse && error.status === 429) {
        this.resendError.set('Too many confirmation requests. Please wait a minute and try again.');
      } else {
        this.resendError.set('We could not process this request right now. Please try again later.');
      }
    } finally {
      this.resendLoading.set(false);
    }
  }
}
