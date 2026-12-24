import { DOCUMENT } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AuthService } from '../../auth/auth.service';
import { BrandLogoComponent } from '../../components/brand-logo/brand-logo';

export type ConfirmEmailState = 'verifying' | 'success' | 'invalid-params' | 'rejected' | 'error';

@Component({
  imports: [ReactiveFormsModule, RouterLink, BrandLogoComponent],
  selector: 'app-confirm-email',
  styleUrl: './confirm-email.scss',
  templateUrl: './confirm-email.html',
})
export class ConfirmEmail implements OnInit {
  private readonly auth = inject(AuthService);
  private readonly route = inject(ActivatedRoute);
  private readonly document = inject(DOCUMENT);
  private readonly formBuilder = inject(NonNullableFormBuilder);
  private submitted = false;

  readonly state = signal<ConfirmEmailState>('verifying');
  readonly statusMessage = signal<string>('Confirming your email address…');
  readonly resendLoading = signal(false);
  readonly resendSuccess = signal<string | null>(null);
  readonly resendError = signal<string | null>(null);
  readonly resendForm = this.formBuilder.group({
    email: ['', [Validators.required, Validators.email, Validators.maxLength(256)]],
  });

  ngOnInit(): void {
    void this.verifyFromLocation();
  }

  async verifyFromLocation(): Promise<void> {
    if (this.submitted) return;

    const params = this.extractParametersAndClearUrl();
    if (!params) {
      this.state.set('invalid-params');
      this.statusMessage.set('This confirmation link is missing required details or is malformed.');
      return;
    }

    this.submitted = true;
    this.state.set('verifying');
    this.statusMessage.set('Confirming your email address…');

    try {
      const message = await this.auth.confirmEmail(params);
      this.state.set('success');
      this.statusMessage.set(message || 'Your email has been confirmed. You can now sign in.');
    } catch (error: unknown) {
      if (error instanceof HttpErrorResponse && error.status === 400) {
        this.state.set('rejected');
        this.statusMessage.set('This confirmation link is invalid, expired, or has already been used.');
      } else {
        this.state.set('error');
        this.statusMessage.set('We could not verify your email right now. Please try again later.');
      }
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
      const message = await this.auth.resendConfirmation({ email: email.trim() });
      this.resendSuccess.set(message);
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

  private extractParametersAndClearUrl(): { userId: string; token: string } | null {
    const win = this.document.defaultView;
    const rawHash = win?.location?.hash ?? '';
    const hashParams = new URLSearchParams(rawHash.startsWith('#') ? rawHash.slice(1) : rawHash);
    const queryMap = this.route.snapshot.queryParamMap;

    const userId = (hashParams.get('userId') ?? queryMap.get('userId') ?? '').trim();
    const token = (hashParams.get('token') ?? queryMap.get('token') ?? '').trim();

    if (win?.history?.replaceState && (rawHash || win.location.search)) {
      win.history.replaceState(null, '', '/confirm-email');
    }

    if (!userId || !token || userId.length > 450 || token.length > 4096) {
      return null;
    }
    return { userId, token };
  }
}
