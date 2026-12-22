import { ComponentFixture, TestBed } from '@angular/core/testing';
import { DOCUMENT } from '@angular/common';
import { signal } from '@angular/core';
import { provideRouter, Router } from '@angular/router';
import { Navbar } from './navbar';
import { AuthService } from '../../auth/auth.service';
import { ToolBookmarkService } from '../../services/tool-bookmark.service';

describe('Navbar', () => {
  let component: Navbar;
  let fixture: ComponentFixture<Navbar>;
  let authState: { initialized: ReturnType<typeof signal<boolean>>; isAuthenticated: ReturnType<typeof signal<boolean>>; currentUser: ReturnType<typeof signal<{ id: string; email: string; roles: string[] } | null>> };

  beforeEach(async () => {
    localStorage.removeItem(ToolBookmarkService.storageKey);
    authState = {
      initialized: signal(false),
      isAuthenticated: signal(false),
      currentUser: signal(null),
    };
    await TestBed.configureTestingModule({
      imports: [Navbar],
      providers: [provideRouter([]), {
        provide: AuthService,
        useValue: { ...authState, logout: vi.fn() },
      }],
    }).compileComponents();

    fixture = TestBed.createComponent(Navbar);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  afterEach(() => localStorage.removeItem(ToolBookmarkService.storageKey));

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('links to bookmarks and immediately reflects the current bookmark count', () => {
    fixture.detectChanges();
    const link = fixture.nativeElement.querySelector('.bookmark-nav') as HTMLAnchorElement;
    const count = link.querySelector('.bookmark-count') as HTMLSpanElement;
    expect(link.getAttribute('href')).toBe('/bookmarks');
    expect(count.textContent?.trim()).toBe('0');
    expect(count.getAttribute('aria-label')).toBe('0 bookmarks');

    const bookmarks = TestBed.inject(ToolBookmarkService);
    bookmarks.add('word-helper');
    bookmarks.add('code-helper');
    fixture.detectChanges();
    expect(count.textContent?.trim()).toBe('2');

    bookmarks.remove('word-helper');
    fixture.detectChanges();
    expect(count.textContent?.trim()).toBe('1');
  });

  it('shows Admin only for an authenticated user with the Admin role', async () => {
    const auth = authState;
    auth.initialized.set(true);
    auth.isAuthenticated.set(true);
    auth.currentUser.set({ id: 'a', email: 'admin@example.test', roles: ['Admin'] });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('a[href="/admin"]')).not.toBeNull();

    auth.currentUser.set({ id: 'u', email: 'user@example.test', roles: ['User'] });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('a[href="/admin"]')).toBeNull();

    auth.isAuthenticated.set(false);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('a[href="/admin"]')).toBeNull();
  });

  it('shows Recommended for You for anonymous and authenticated users and scrolls directly on /', async () => {
    fixture.detectChanges();
    const link = fixture.nativeElement.querySelector('.recommended-nav') as HTMLAnchorElement;
    expect(link).not.toBeNull();
    expect(link.textContent?.trim()).toBe('Recommended for You');

    const doc = TestBed.inject(DOCUMENT);
    const target = doc.createElement('section');
    target.id = 'recommended-for-you';
    const scrollIntoView = vi.fn();
    target.scrollIntoView = scrollIntoView;
    doc.body.appendChild(target);

    const router = TestBed.inject(Router);
    const navigateSpy = vi.spyOn(router, 'navigate');

    try {
      // Already on '/' -> scrolls directly without calling router.navigate
      link.click();
      await fixture.whenStable();
      expect(navigateSpy).not.toHaveBeenCalled();
      expect(scrollIntoView).toHaveBeenCalledWith({ behavior: 'smooth', block: 'start' });

      // Authenticated user also sees link
      authState.initialized.set(true);
      authState.isAuthenticated.set(true);
      fixture.detectChanges();
      expect(fixture.nativeElement.querySelector('.recommended-nav')).not.toBeNull();
    } finally {
      target.remove();
    }
  });

  it('navigates to /#recommended-for-you from another route and handles missing target safely', async () => {
    const router = TestBed.inject(Router);
    Object.defineProperty(router, 'url', { value: '/ai-tools', configurable: true });
    const navigateSpy = vi.spyOn(router, 'navigate').mockResolvedValue(true);

    const doc = TestBed.inject(DOCUMENT);
    const target = doc.createElement('section');
    target.id = 'recommended-for-you';
    const scrollIntoView = vi.fn();
    target.scrollIntoView = scrollIntoView;
    doc.body.appendChild(target);

    try {
      const link = fixture.nativeElement.querySelector('.recommended-nav') as HTMLAnchorElement;
      link.click();
      await fixture.whenStable();
      await new Promise((resolve) => setTimeout(resolve, 10));

      expect(navigateSpy).toHaveBeenCalledWith(['/'], { fragment: 'recommended-for-you' });
      expect(scrollIntoView).toHaveBeenCalledWith({ behavior: 'smooth', block: 'start' });

      // Missing target does not throw
      target.remove();
      await expect(component.navigateToRecommendations(new Event('click'))).resolves.toBeUndefined();
    } finally {
      target.remove();
    }
  });
});
