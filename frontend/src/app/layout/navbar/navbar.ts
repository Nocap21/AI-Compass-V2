import { DOCUMENT } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { Router, RouterLink, RouterLinkActive } from '@angular/router';
import { AuthService } from '../../auth/auth.service';
import { ToolBookmarkService } from '../../services/tool-bookmark.service';

@Component({
  imports: [RouterLink, RouterLinkActive],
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
