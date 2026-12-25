import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { computed, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AuthService } from '../../auth/auth.service';
import type { AuthenticatedUser } from '../../auth/auth.models';
import { OnboardingPrompt } from './onboarding-prompt';

class MockAuthService {
  private readonly token = signal<string | null>('token-u1');
  readonly currentUser = signal<AuthenticatedUser | null>({
    id: 'user-1',
    email: 'u1@example.test',
    roles: ['User'],
    fullName: 'User 1',
  });
  readonly isAuthenticated = computed(() => this.token() !== null && this.currentUser() !== null);
}

describe('OnboardingPrompt', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [OnboardingPrompt],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useClass: MockAuthService },
      ],
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    TestBed.resetTestingModule();
  });

  it('shows onboarding for first-time user and allows saving or skipping', async () => {
    const fixture = TestBed.createComponent(OnboardingPrompt);
    fixture.detectChanges();

    httpMock.expectOne('/api/preferences').flush({
      onboardingCompleted: false,
      onboardingSkipped: false,
      hasConfiguredInterests: false,
      browsingHistoryEnabled: false,
      categoryIds: [],
      useCaseIds: [],
      updatedAt: null,
    });
    await fixture.whenStable();
    fixture.detectChanges();

    httpMock.expectOne('/api/categories').flush([
      { id: 1, name: 'Writing', slug: 'writing', description: null },
    ]);
    httpMock.expectOne('/api/use-cases').flush([
      { id: 2, name: 'Coding', slug: 'coding', description: null },
    ]);
    await Promise.resolve();
    await Promise.resolve();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('What AI tools are you looking for?');
    const saveBtn = fixture.nativeElement.querySelector('.primary-button') as HTMLButtonElement;
    expect(saveBtn.disabled).toBe(true);

    const chips = fixture.nativeElement.querySelectorAll('.choice-chip') as NodeListOf<HTMLButtonElement>;
    chips[0].click();
    chips[1].click();
    fixture.detectChanges();
    expect(saveBtn.disabled).toBe(false);

    const skipBtn = fixture.nativeElement.querySelector('footer .secondary-button') as HTMLButtonElement;
    skipBtn.click();
    fixture.detectChanges();

    const skipReq = httpMock.expectOne('/api/preferences/skip-onboarding');
    expect(skipReq.request.method).toBe('POST');
    skipReq.flush({
      onboardingCompleted: false,
      onboardingSkipped: true,
      hasConfiguredInterests: false,
      browsingHistoryEnabled: false,
      categoryIds: [],
      useCaseIds: [],
      updatedAt: '2026-12-22T00:00:00Z',
    });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('.onboarding-backdrop')).toBeNull();
  });

  it('moves focus into dialog, traps Tab/Shift+Tab, dismisses on Escape when allowed, and restores focus', async () => {
    const trigger = document.createElement('button');
    document.body.appendChild(trigger);
    trigger.focus();

    const fixture = TestBed.createComponent(OnboardingPrompt);
    fixture.detectChanges();

    httpMock.expectOne('/api/preferences').flush({
      onboardingCompleted: false,
      onboardingSkipped: false,
      hasConfiguredInterests: false,
      browsingHistoryEnabled: false,
      categoryIds: [],
      useCaseIds: [],
      updatedAt: null,
    });
    await fixture.whenStable();
    fixture.detectChanges();

    httpMock.expectOne('/api/categories').flush([{ id: 1, name: 'Writing', slug: 'writing', description: null }]);
    httpMock.expectOne('/api/use-cases').flush([{ id: 2, name: 'Coding', slug: 'coding', description: null }]);
    await Promise.resolve();
    await Promise.resolve();
    await fixture.whenStable();
    fixture.detectChanges();

    const dialog = fixture.nativeElement.querySelector('[role="dialog"]') as HTMLElement;
    expect(dialog.contains(document.activeElement)).toBe(true);

    const focusables = Array.from(dialog.querySelectorAll<HTMLElement>('button:not([disabled])'));
    const first = focusables[0];
    const last = focusables[focusables.length - 1];

    last.focus();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Tab', bubbles: true }));
    expect(document.activeElement).toBe(first);

    first.focus();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Tab', shiftKey: true, bubbles: true }));
    expect(document.activeElement).toBe(last);

    fixture.componentInstance.saving.set(true);
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    httpMock.expectNone('/api/preferences/skip-onboarding');

    fixture.componentInstance.saving.set(false);
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    const skipReq = httpMock.expectOne('/api/preferences/skip-onboarding');
    skipReq.flush({
      onboardingCompleted: false,
      onboardingSkipped: true,
      hasConfiguredInterests: false,
      browsingHistoryEnabled: false,
      categoryIds: [],
      useCaseIds: [],
      updatedAt: '2026-12-22T00:00:00Z',
    });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('[role="dialog"]')).toBeNull();
    expect(document.activeElement).toBe(trigger);
    trigger.remove();
  });
});
