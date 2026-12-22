import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { computed, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AuthService } from '../auth/auth.service';
import type { AuthenticatedUser } from '../auth/auth.models';
import { RecommendationService } from './recommendation.service';

class MockAuthService {
  private readonly token = signal<string | null>(null);
  readonly currentUser = signal<AuthenticatedUser | null>(null);
  readonly isAuthenticated = computed(() => this.token() !== null && this.currentUser() !== null);

  signIn(userId: string): void {
    this.token.set(`token-${userId}`);
    this.currentUser.set({ id: userId, email: `${userId}@example.test`, roles: ['User'], fullName: 'User' });
  }

  signOut(): void {
    this.token.set(null);
    this.currentUser.set(null);
  }
}

describe('RecommendationService', () => {
  let mockAuth: MockAuthService;
  let httpMock: HttpTestingController;
  let service: RecommendationService;

  beforeEach(() => {
    mockAuth = new MockAuthService();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: mockAuth },
      ],
    });
    httpMock = TestBed.inject(HttpTestingController);
    service = TestBed.inject(RecommendationService);
  });

  afterEach(() => {
    httpMock.verify();
    TestBed.resetTestingModule();
  });

  it('loads preferences on sign in, detects onboarding, and clears state on sign out', async () => {
    mockAuth.signIn('user-1');
    TestBed.flushEffects();

    const prefReq = httpMock.expectOne('/api/preferences');
    prefReq.flush({
      onboardingCompleted: false,
      onboardingSkipped: false,
      hasConfiguredInterests: false,
      browsingHistoryEnabled: false,
      categoryIds: [],
      useCaseIds: [],
      updatedAt: null,
    });
    await Promise.resolve();

    expect(service.needsOnboarding()).toBe(true);

    mockAuth.signOut();
    TestBed.flushEffects();
    expect(service.preferences()).toBeNull();
    expect(service.needsOnboarding()).toBe(false);
  });

  it('records tool views only when browsing history is enabled', async () => {
    mockAuth.signIn('user-1');
    TestBed.flushEffects();
    httpMock.expectOne('/api/preferences').flush({
      onboardingCompleted: true,
      onboardingSkipped: false,
      hasConfiguredInterests: true,
      browsingHistoryEnabled: false,
      categoryIds: [1],
      useCaseIds: [],
      updatedAt: '2026-12-22T00:00:00Z',
    });
    await Promise.resolve();

    // Disabled -> no HTTP request
    service.recordToolView('alpha');
    httpMock.expectNone('/api/recommendations/history/alpha');

    // Enable -> sends POST on view
    const togglePromise = service.updateBrowsingHistorySetting(true);
    const toggleReq = httpMock.expectOne('/api/preferences/browsing-history');
    expect(toggleReq.request.method).toBe('PUT');
    toggleReq.flush({
      onboardingCompleted: true,
      onboardingSkipped: false,
      hasConfiguredInterests: true,
      browsingHistoryEnabled: true,
      categoryIds: [1],
      useCaseIds: [],
      updatedAt: '2026-12-22T00:01:00Z',
    });
    await togglePromise;
    httpMock.expectOne('/api/recommendations').flush({ configured: true, items: [] });

    service.recordToolView('alpha');
    const historyReq = httpMock.expectOne('/api/recommendations/history/alpha');
    expect(historyReq.request.method).toBe('POST');
    historyReq.flush(null, { status: 204, statusText: 'No Content' });
  });
});
