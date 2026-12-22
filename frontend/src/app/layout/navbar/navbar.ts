import { Component, inject, signal } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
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
  readonly loggingOut = signal(false);
  readonly logoutNotice = signal<string | null>(null);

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
