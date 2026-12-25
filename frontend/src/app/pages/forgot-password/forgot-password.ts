import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../auth/auth.service';
import { BrandLogoComponent } from '../../components/brand-logo/brand-logo';

@Component({
  selector: 'app-forgot-password',
  imports: [ReactiveFormsModule, RouterLink, BrandLogoComponent],
  templateUrl: './forgot-password.html',
  styleUrl: './forgot-password.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ForgotPassword {
  private readonly fb = inject(FormBuilder);
  private readonly auth = inject(AuthService);

  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly success = signal<string | null>(null);

  readonly form = this.fb.nonNullable.group({
    email: ['', [Validators.required, Validators.email, Validators.maxLength(256)]],
  });

  async submit(): Promise<void> {
    if (this.form.invalid || this.loading()) {
      this.form.markAllAsTouched();
      return;
    }

    this.loading.set(true);
    this.error.set(null);
    this.success.set(null);

    try {
      const message = await this.auth.requestPasswordReset({
        email: this.form.controls.email.value.trim(),
      });
      this.success.set(message);
    } catch (err: unknown) {
      if (err instanceof HttpErrorResponse && err.status === 429) {
        this.error.set('Too many password reset requests. Please wait a minute and try again.');
      } else {
        this.error.set('We could not process this request right now. Please try again later.');
      }
    } finally {
      this.loading.set(false);
    }
  }
}
