import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { Component } from '@angular/core';
import { AuthService } from '../../auth/auth.service';
import { AdminNav } from './admin-nav';

@Component({ template: '' })
class DummyPage {}

describe('AdminNav', () => {
  let fixture: ComponentFixture<AdminNav>;
  let auth: { logout: ReturnType<typeof vi.fn> };
  let router: Router;

  beforeEach(async () => {
    auth = {
      logout: vi.fn().mockResolvedValue(true),
    };

    await TestBed.configureTestingModule({
      imports: [AdminNav],
      providers: [
        provideRouter([
          { path: '', component: DummyPage },
          { path: 'login', component: DummyPage },
          { path: 'admin', component: DummyPage },
          { path: 'admin/acquisition', component: DummyPage },
        ]),
        { provide: AuthService, useValue: auth },
      ],
    }).compileComponents();

    router = TestBed.inject(Router);
    await router.navigateByUrl('/admin/acquisition');
    fixture = TestBed.createComponent(AdminNav);
    fixture.detectChanges();
  });

  it('renders a View Public Site link pointing to / and preserves active nav accessibility', () => {
    const publicLink = fixture.nativeElement.querySelector('a[href="/"]') as HTMLAnchorElement | null;
    expect(publicLink).not.toBeNull();
    expect(publicLink?.textContent?.trim()).toBe('View Public Site');

    const activeLink = fixture.nativeElement.querySelector('a[href="/admin/acquisition"]') as HTMLAnchorElement | null;
    expect(activeLink).not.toBeNull();
    expect(activeLink?.classList.contains('active')).toBe(true);
    expect(activeLink?.getAttribute('aria-current')).toBe('page');
  });

  it('calls AuthService.logout() and navigates to /login when Logout is clicked', async () => {
    const navigateSpy = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);
    const logoutButton = fixture.nativeElement.querySelector('.admin-nav-actions button') as HTMLButtonElement;
    expect(logoutButton.textContent?.trim()).toBe('Logout');

    logoutButton.click();
    await fixture.whenStable();

    expect(auth.logout).toHaveBeenCalledTimes(1);
    expect(navigateSpy).toHaveBeenCalledWith('/login');
  });
});
