import { Component, inject, signal } from '@angular/core';
import { AbstractControl, NonNullableFormBuilder, ReactiveFormsModule, ValidationErrors, ValidatorFn, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../auth/auth.service';
import { BrandLogoComponent } from '../../components/brand-logo/brand-logo';

@Component({
  imports: [ReactiveFormsModule, RouterLink, BrandLogoComponent],
  selector: 'app-signup',
  styleUrl: './signup.scss',
  templateUrl: './signup.html',
})
export class Signup {
  private readonly formBuilder = inject(NonNullableFormBuilder);
  private readonly auth = inject(AuthService);
  readonly loading = signal(false);
  readonly successMessage = signal<string | null>(null);
  readonly errorMessage = signal<string | null>(null);
  readonly form = this.formBuilder.group({
    fullName: ['', [Validators.required, Validators.pattern(/\S/), Validators.maxLength(200)]],
    email: ['', [Validators.required, Validators.email, Validators.maxLength(256)]],
    password: ['', [Validators.required, identityPasswordValidator]],
    confirmPassword: ['', Validators.required],
  }, { validators: matchingPasswordsValidator });

  async submit(): Promise<void> {
    this.successMessage.set(null);
    this.errorMessage.set(null);
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.loading.set(true);
    try {
      const { fullName, email, password } = this.form.getRawValue();
      this.successMessage.set(await this.auth.register({
        fullName: fullName.trim(),
        email: email.trim(),
        password,
      }));
      this.form.reset();
    } catch {
      this.errorMessage.set('We could not process this request right now. Please try again later.');
    } finally {
      this.loading.set(false);
    }
  }
}

const identityPasswordValidator: ValidatorFn = (control: AbstractControl): ValidationErrors | null => {
  const value = String(control.value ?? '');
  if (!value) return null;
  const valid = value.length >= 12 && /\p{Lu}/u.test(value) && /\p{Ll}/u.test(value) &&
    /\p{Nd}/u.test(value) && /[^\p{L}\p{N}]/u.test(value) && new Set(value.split('')).size >= 4;
  return valid ? null : { identityPassword: true };
};

const matchingPasswordsValidator: ValidatorFn = (group: AbstractControl): ValidationErrors | null => {
  const password = group.get('password')?.value;
  const confirmation = group.get('confirmPassword')?.value;
  return !confirmation || password === confirmation ? null : { passwordMismatch: true };
};
