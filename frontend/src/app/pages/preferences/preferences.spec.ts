import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '../../auth/auth.service';
import { Preferences } from './preferences';

describe('Preferences', () => {
  let httpMock: HttpTestingController;
  const mockAuth = {
    isAuthenticated: signal(true),
    currentUser: signal({ id: 'user-1', email: 'u1@example.test', roles: ['User'], fullName: 'User 1' }),
    initialized: signal(true),
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [Preferences],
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

  it('loads, updates preferences, toggles browsing history, and clears history with confirmation', async () => {
    const fixture = TestBed.createComponent(Preferences);
    fixture.detectChanges();

    httpMock.expectOne('/api/preferences').flush({
      onboardingCompleted: true,
      onboardingSkipped: false,
      hasConfiguredInterests: true,
      browsingHistoryEnabled: false,
      categoryIds: [1],
      useCaseIds: [2],
      updatedAt: '2026-12-22T00:00:00Z',
    });
    httpMock.expectOne('/api/categories').flush([
      { id: 1, name: 'Writing', slug: 'writing', description: null },
      { id: 2, name: 'Coding', slug: 'coding', description: null },
    ]);
    httpMock.expectOne('/api/use-cases').flush([
      { id: 2, name: 'Coding', slug: 'coding', description: null },
      { id: 3, name: 'Research', slug: 'research', description: null },
    ]);
    await Promise.resolve();
    await Promise.resolve();
    await fixture.whenStable();
    fixture.detectChanges();

    const chips = fixture.nativeElement.querySelectorAll('.choice-chip') as NodeListOf<HTMLButtonElement>;
    chips[1].click(); // Add Coding category
    fixture.detectChanges();

    const saveBtn = fixture.nativeElement.querySelector('.primary-button') as HTMLButtonElement;
    saveBtn.click();
    fixture.detectChanges();

    const saveReq = httpMock.expectOne('/api/preferences');
    expect(saveReq.request.method).toBe('PUT');
    expect(saveReq.request.body).toEqual({ categoryIds: [1, 2], useCaseIds: [2] });
    saveReq.flush({
      onboardingCompleted: true,
      onboardingSkipped: false,
      hasConfiguredInterests: true,
      browsingHistoryEnabled: false,
      categoryIds: [1, 2],
      useCaseIds: [2],
      updatedAt: '2026-12-22T00:01:00Z',
    });
    await Promise.resolve();
    await Promise.resolve();
    await fixture.whenStable();
    httpMock.expectOne('/api/recommendations').flush({ configured: true, items: [] });
    await Promise.resolve();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Preferences saved.');

    // Toggle browsing history ON
    const switchBtn = fixture.nativeElement.querySelector('[role="switch"]') as HTMLButtonElement;
    expect(switchBtn.getAttribute('aria-checked')).toBe('false');
    switchBtn.click();
    fixture.detectChanges();

    const toggleReq = httpMock.expectOne('/api/preferences/browsing-history');
    expect(toggleReq.request.body).toEqual({ enabled: true });
    toggleReq.flush({
      onboardingCompleted: true,
      onboardingSkipped: false,
      hasConfiguredInterests: true,
      browsingHistoryEnabled: true,
      categoryIds: [1, 2],
      useCaseIds: [2],
      updatedAt: '2026-12-22T00:02:00Z',
    });
    await Promise.resolve();
    await Promise.resolve();
    await fixture.whenStable();
    httpMock.expectOne('/api/recommendations').flush({ configured: true, items: [] });
    await Promise.resolve();
    fixture.detectChanges();
    expect(switchBtn.getAttribute('aria-checked')).toBe('true');

    // Clear browsing history with confirmation
    const clearBtn = fixture.nativeElement.querySelector('.danger-outline-button') as HTMLButtonElement;
    clearBtn.click();
    fixture.detectChanges();
    const confirmBtn = fixture.nativeElement.querySelector('.danger-button') as HTMLButtonElement;
    confirmBtn.click();
    fixture.detectChanges();

    const delReq = httpMock.expectOne('/api/preferences/browsing-history');
    expect(delReq.request.method).toBe('DELETE');
    delReq.flush(null, { status: 204, statusText: 'No Content' });
    await Promise.resolve();
    await Promise.resolve();
    await fixture.whenStable();
    httpMock.expectOne('/api/recommendations').flush({ configured: true, items: [] });
    await Promise.resolve();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Your browsing history has been cleared.');
  });
});
