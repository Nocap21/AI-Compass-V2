import { DOCUMENT } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterLinkActive } from '@angular/router';
import { filter, map } from 'rxjs';
import { AuthService } from '../../auth/auth.service';
import { BrandLogoComponent } from '../../components/brand-logo/brand-logo';
import { ToolBookmarkService } from '../../services/tool-bookmark.service';
import { isModifiedNavigationClick, scrollDocumentToTop } from '../../utils/navigation-scroll';

@Component({
  imports: [RouterLink, RouterLinkActive, BrandLogoComponent],
  selector: 'app-navbar',
  styleUrl: './navbar.scss',
  templateUrl: './navbar.html',
})
export class Navbar {
  readonly auth = inject(AuthService);
  readonly bookmarks = inject(ToolBookmarkService);
  private readonly router = inject(Router);
  private readonly document = inject(DOCUMENT);
  readonly loggingOut = signal(false);
  readonly logoutNotice = signal<string | null>(null);
  private readonly currentUrl = toSignal(
    this.router.events.pipe(
      filter((event): event is NavigationEnd => event instanceof NavigationEnd),
      map((event) => event.urlAfterRedirects),
    ),
    { initialValue: this.router.url },
  );
  readonly isHomeActive = computed(() => {
    const path = this.currentUrl().split('#')[0].split('?')[0];
    return path === '/' || path === '';
  });
  readonly isAiToolsActive = computed(() => {
    const path = this.currentUrl().split('#')[0].split('?')[0];
    return path === '/ai-tools' || path.startsWith('/ai-tools/');
  });

  async navigateToHome(event: Event): Promise<void> {
    if (this.isModifiedClick(event)) return;
    event.preventDefault();

    const currentPath = this.router.url.split('#')[0].split('?')[0];
    if (currentPath === '/' || currentPath === '') {
      if (this.router.url.includes('#')) {
        await this.router.navigate(['/']);
      }
      this.scrollToTop();
      return;
    }

    const navigated = await this.router.navigate(['/']);
    if (navigated) {
      this.scrollToTop();
      this.document.defaultView?.requestAnimationFrame?.(() => this.scrollToTop());
    }
  }

  async navigateToAiTools(event: Event): Promise<void> {
    if (this.isModifiedClick(event)) return;
    event.preventDefault();

    const currentPath = this.router.url.split('#')[0].split('?')[0];
    if (currentPath === '/ai-tools') {
      this.scrollToTop();
      return;
    }

    const navigated = await this.router.navigate(['/ai-tools']);
    if (navigated) {
      this.scrollToTop();
      setTimeout(() => this.scrollToTop(), 0);
    }
  }

  async navigateToRecommendations(event: Event): Promise<void> {
    event.preventDefault();
    const currentPath = this.router.url.split('#')[0].split('?')[0];
    if (currentPath === '/') {
      this.scrollToRecommendations();
      return;
    }

    const navigated = await this.router.navigate(['/'], { fragment: 'recommended-for-you' });
    if (navigated) {
      setTimeout(() => this.scrollToRecommendations(), 0);
    }
  }

  private scrollToRecommendations(): void {
    const target = this.document.getElementById('recommended-for-you');
    if (target && typeof target.scrollIntoView === 'function') {
      target.scrollIntoView({ behavior: 'smooth', block: 'start' });
    }
  }

  private scrollToTop(): void {
    scrollDocumentToTop(this.document);
  }

  private isModifiedClick(event: Event): boolean {
    return isModifiedNavigationClick(event);
  }

  async logout(): Promise<void> {
    this.loggingOut.set(true);
    this.logoutNotice.set(null);
    const serverConfirmed = await this.auth.logout();
    if (!serverConfirmed) {
      this.logoutNotice.set('This page is now signed out, but the server could not confirm session revocation.');
    }
    this.loggingOut.set(false);
  }
}
