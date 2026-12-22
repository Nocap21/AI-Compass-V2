import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { computed, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '../../auth/auth.service';
import type { AuthenticatedUser } from '../../auth/auth.models';
import { Home } from './home';

class MockAuthService {
  private readonly token = signal<string | null>(null);
  readonly currentUser = signal<AuthenticatedUser | null>(null);
  readonly isAuthenticated = computed(() => this.token() !== null && this.currentUser() !== null);

  signIn(userId: string): void {
    this.token.set(`token-${userId}`);
    this.currentUser.set({ id: userId, email: `${userId}@example.test`, roles: ['User'], fullName: 'User' });
  }
}

describe('Home', () => {
  let mockAuth: MockAuthService;
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    mockAuth = new MockAuthService();
    await TestBed.configureTestingModule({
      imports: [Home],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: mockAuth },
      ],
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    TestBed.resetTestingModule();
  });

  it('shows login prompt in Recommended for You when anonymous', () => {
    const fixture = TestBed.createComponent(Home);
    fixture.detectChanges();

    const section = fixture.nativeElement.querySelector('#recommended-for-you');
    expect(section).not.toBeNull();
    expect(fixture.nativeElement.textContent).toContain('Recommended for You');
    expect(fixture.nativeElement.textContent).toContain('Sign in to set your interests');
  });

  it('shows configure prompt when authenticated with no preferences, and renders up to 3 recommendations when configured', async () => {
    mockAuth.signIn('user-1');
    const fixture = TestBed.createComponent(Home);
    fixture.detectChanges();

    httpMock.expectOne('/api/preferences').flush({
      onboardingCompleted: false,
      onboardingSkipped: true,
      hasConfiguredInterests: false,
      browsingHistoryEnabled: false,
      categoryIds: [],
      useCaseIds: [],
      updatedAt: null,
    });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Configure interests');

    // Simulate preferences updated and recommendations loaded
    const recService = fixture.componentInstance.recommendationService;
    recService.preferences.set({
      onboardingCompleted: true,
      onboardingSkipped: false,
      hasConfiguredInterests: true,
      browsingHistoryEnabled: false,
      categoryIds: [1],
      useCaseIds: [],
      updatedAt: '2026-12-22T00:00:00Z',
    });
    fixture.detectChanges();

    httpMock.expectOne('/api/recommendations').flush({
      configured: true,
      items: [
        {
          id: 1,
          name: 'Alpha AI',
          slug: 'alpha-ai',
          shortDescription: 'Alpha summary',
          officialUrl: 'https://example.test/alpha',
          logoUrl: null,
          category: { id: 1, name: 'Writing', slug: 'writing', description: null },
          score: 10,
        },
        {
          id: 2,
          name: 'Beta AI',
          slug: 'beta-ai',
          shortDescription: 'Beta summary',
          officialUrl: 'https://example.test/beta',
          logoUrl: null,
          category: { id: 1, name: 'Writing', slug: 'writing', description: null },
          score: 10,
        },
      ],
    });
    await fixture.whenStable();
    fixture.detectChanges();

    const cards = fixture.nativeElement.querySelectorAll('.recommendation-card');
    expect(cards.length).toBe(2);
    expect(fixture.nativeElement.textContent).toContain('Alpha AI');
    expect(fixture.nativeElement.textContent).toContain('Beta AI');
  });
});
