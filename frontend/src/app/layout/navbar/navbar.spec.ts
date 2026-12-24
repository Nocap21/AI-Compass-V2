import { ComponentFixture, TestBed } from '@angular/core/testing';
import { DOCUMENT } from '@angular/common';
import { signal } from '@angular/core';
import { provideRouter, Router } from '@angular/router';
import { Navbar } from './navbar';
import { AuthService } from '../../auth/auth.service';
import { ToolBookmarkService } from '../../services/tool-bookmark.service';
import { routes } from '../../app.routes';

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
      providers: [provideRouter(routes), {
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

  it('links to /compare-tools via Compare and navigates cleanly while preserving /compare', async () => {
    fixture.detectChanges();
    const link = fixture.nativeElement.querySelector('.compare-nav') as HTMLAnchorElement;
    expect(link).not.toBeNull();
    expect(link.textContent?.trim()).toBe('Compare');
    expect(link.getAttribute('href')).toBe('/compare-tools');

    const router = TestBed.inject(Router);
    await router.navigateByUrl('/compare-tools');
    fixture.detectChanges();
    expect(router.url).toBe('/compare-tools');
    expect(link.classList.contains('is-active')).toBe(true);

    const layoutChildren = routes.find((candidate) => candidate.path === '')?.children ?? [];
    expect(layoutChildren.find((candidate) => candidate.path === 'compare')).toBeDefined();
    expect(layoutChildren.find((candidate) => candidate.path === 'compare-tools')).toBeDefined();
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
    expect(fixture.nativeElement.querySelector('a[href="/preferences"]')).toBeNull();
    expect(fixture.nativeElement.querySelector('a[href="/collections"]')).toBeNull();

    auth.isAuthenticated.set(false);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('a[href="/admin"]')).toBeNull();
    expect(fixture.nativeElement.querySelector('a[href="/preferences"]')).toBeNull();
    expect(fixture.nativeElement.querySelector('a[href="/collections"]')).toBeNull();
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

  it('scrolls to top without resetting query params when clicking AI Tools while already on /ai-tools', async () => {
    fixture.detectChanges();
    const router = TestBed.inject(Router);
    Object.defineProperty(router, 'url', { value: '/ai-tools?search=chatgpt&page=2', configurable: true });
    const navigateSpy = vi.spyOn(router, 'navigate');

    const doc = TestBed.inject(DOCUMENT);
    const win = doc.defaultView!;
    const scrollToSpy = vi.spyOn(win, 'scrollTo').mockImplementation(() => {});
    doc.documentElement.scrollTop = 450;

    const link = fixture.nativeElement.querySelector('.ai-tools-nav') as HTMLAnchorElement;
    expect(link).not.toBeNull();
    link.click();
    await fixture.whenStable();

    expect(navigateSpy).not.toHaveBeenCalled();
    expect(scrollToSpy).toHaveBeenCalledWith({ top: 0, left: 0, behavior: 'instant' });
    expect(doc.documentElement.scrollTop).toBe(0);
    scrollToSpy.mockRestore();
  });

  it('navigates to /ai-tools and resets scroll to top when clicked from another page', async () => {
    fixture.detectChanges();
    const router = TestBed.inject(Router);
    Object.defineProperty(router, 'url', { value: '/ai-tools/chatgpt', configurable: true });
    const navigateSpy = vi.spyOn(router, 'navigate').mockResolvedValue(true);

    const doc = TestBed.inject(DOCUMENT);
    const win = doc.defaultView!;
    const scrollToSpy = vi.spyOn(win, 'scrollTo').mockImplementation(() => {});
    doc.documentElement.scrollTop = 600;

    const link = fixture.nativeElement.querySelector('.ai-tools-nav') as HTMLAnchorElement;
    link.click();
    await fixture.whenStable();
    await new Promise((resolve) => setTimeout(resolve, 10));

    expect(navigateSpy).toHaveBeenCalledWith(['/ai-tools']);
    expect(scrollToSpy).toHaveBeenCalledWith({ top: 0, left: 0, behavior: 'instant' });
    expect(doc.documentElement.scrollTop).toBe(0);
    scrollToSpy.mockRestore();
  });

  it('scrolls to top on Home click when already on / and clears fragment when on /#recommended-for-you', async () => {
    fixture.detectChanges();
    const router = TestBed.inject(Router);
    Object.defineProperty(router, 'url', { value: '/', configurable: true });
    const navigateSpy = vi.spyOn(router, 'navigate').mockResolvedValue(true);

    const doc = TestBed.inject(DOCUMENT);
    const win = doc.defaultView!;
    const scrollToSpy = vi.spyOn(win, 'scrollTo').mockImplementation(() => {});
    doc.documentElement.scrollTop = 500;

    const link = fixture.nativeElement.querySelector('.home-nav') as HTMLAnchorElement;
    expect(link).not.toBeNull();
    link.click();
    await fixture.whenStable();

    expect(navigateSpy).not.toHaveBeenCalled();
    expect(scrollToSpy).toHaveBeenCalledWith({ top: 0, left: 0, behavior: 'instant' });
    expect(doc.documentElement.scrollTop).toBe(0);

    Object.defineProperty(router, 'url', { value: '/#recommended-for-you', configurable: true });
    doc.documentElement.scrollTop = 700;
    link.click();
    await fixture.whenStable();

    expect(navigateSpy).toHaveBeenCalledWith(['/']);
    expect(doc.documentElement.scrollTop).toBe(0);
    scrollToSpy.mockRestore();
  });

  it('navigates to / and resets scroll to top when Home is clicked from another page', async () => {
    fixture.detectChanges();
    const router = TestBed.inject(Router);
    Object.defineProperty(router, 'url', { value: '/ai-tools', configurable: true });
    const navigateSpy = vi.spyOn(router, 'navigate').mockResolvedValue(true);

    const doc = TestBed.inject(DOCUMENT);
    const win = doc.defaultView!;
    const scrollToSpy = vi.spyOn(win, 'scrollTo').mockImplementation(() => {});
    doc.documentElement.scrollTop = 850;

    const link = fixture.nativeElement.querySelector('.home-nav') as HTMLAnchorElement;
    link.click();
    await fixture.whenStable();
    await new Promise((resolve) => setTimeout(resolve, 25));

    expect(navigateSpy).toHaveBeenCalledWith(['/']);
    expect(scrollToSpy).toHaveBeenCalledWith({ top: 0, left: 0, behavior: 'instant' });
    expect(doc.documentElement.scrollTop).toBe(0);
    scrollToSpy.mockRestore();
  });
});
