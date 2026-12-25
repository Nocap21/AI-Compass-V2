import { DOCUMENT } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { AbstractControl, FormBuilder, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ValidationProblemResponse } from '../../auth/auth.models';
import { AuthService } from '../../auth/auth.service';
import { BrandLogoComponent } from '../../components/brand-logo/brand-logo';

@Component({
  selector: 'app-reset-password',
  imports: [ReactiveFormsModule, RouterLink, BrandLogoComponent],
  templateUrl: './reset-password.html',
  styleUrl: './reset-password.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ResetPassword implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly auth = inject(AuthService);
  private readonly document = inject(DOCUMENT);

  readonly state = signal<'ready' | 'success' | 'invalid-link'>('ready');
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly successMessage = signal<string | null>(null);

  private resetParams: { userId: string; token: string } | null = null;

  readonly form = this.fb.nonNullable.group(
    {
      newPassword: ['', [Validators.required, Validators.maxLength(256), identityPasswordValidator]],
      confirmPassword: ['', [Validators.required]],
    },
    { validators: matchingPasswordsValidator },
  );

  ngOnInit(): void {
    this.resetParams = this.extractParametersAndClearUrl();
    if (!this.resetParams) {
      this.state.set('invalid-link');
    }
  }

  async submit(): Promise<void> {
    if (!this.resetParams) {
      this.state.set('invalid-link');
      return;
    }

    if (this.form.invalid || this.loading()) {
      this.form.markAllAsTouched();
      return;
    }

    this.loading.set(true);
    this.error.set(null);

    try {
      const message = await this.auth.resetPassword({
        userId: this.resetParams.userId,
        token: this.resetParams.token,
        newPassword: this.form.controls.newPassword.value,
      });
      this.successMessage.set(message);
      this.state.set('success');
      this.resetParams = null;
    } catch (err: unknown) {
      if (err instanceof HttpErrorResponse && err.status === 429) {
        this.error.set('Too many password reset attempts. Please wait a minute and try again.');
      } else if (err instanceof HttpErrorResponse && err.status === 400) {
        const validationErrors = (err.error as ValidationProblemResponse | null)?.errors;
        if (validationErrors && Object.keys(validationErrors).length > 0) {
          this.error.set('Password does not meet the required security requirements.');
        } else {
          this.error.set('This password reset link is invalid or has expired. Request a new one.');
          this.state.set('invalid-link');
          this.resetParams = null;
        }
      } else {
        this.error.set('We could not reset your password right now. Please try again later.');
      }
    } finally {
      this.loading.set(false);
    }
  }

  private extractParametersAndClearUrl(): { userId: string; token: string } | null {
    const win = this.document.defaultView;
    const rawHash = win?.location?.hash ?? '';
    const hashParams = new URLSearchParams(rawHash.startsWith('#') ? rawHash.slice(1) : rawHash);

    const userId = (hashParams.get('userId') ?? '').trim();
    const token = (hashParams.get('token') ?? '').trim();

    if (win?.history?.replaceState && (rawHash || win.location.search)) {
      win.history.replaceState(null, '', '/reset-password');
    }

    if (!userId || !token || userId.length > 450 || token.length > 4096) {
      return null;
    }
    return { userId, token };
  }
}

export function identityPasswordValidator(control: AbstractControl<string>): ValidationErrors | null {
  const value = control.value ?? '';
  if (!value) return null;
  const hasRequiredShape = value.length >= 12 && /[A-Z]/.test(value) && /[a-z]/.test(value) &&
    /\d/.test(value) && /[^A-Za-z0-9]/.test(value) && new Set(value).size >= 4;
  return hasRequiredShape ? null : { passwordPolicy: true };
}

export function matchingPasswordsValidator(control: AbstractControl): ValidationErrors | null {
  const password = control.get('newPassword')?.value ?? '';
  const confirm = control.get('confirmPassword')?.value ?? '';
  return confirm && password !== confirm ? { passwordMismatch: true } : null;
}
