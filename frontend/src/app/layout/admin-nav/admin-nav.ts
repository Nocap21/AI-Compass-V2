import { Component, inject, signal } from '@angular/core';
import { Router, RouterLink, RouterLinkActive } from '@angular/router';
import { AuthService } from '../../auth/auth.service';

@Component({
  selector: 'app-admin-nav',
  imports: [RouterLink, RouterLinkActive],
  template: `
    <aside class="admin-nav" aria-label="Admin navigation">
      <h2>Administration</h2>
      <nav>
        <a routerLink="/admin" routerLinkActive="active" [routerLinkActiveOptions]="{ exact: true }" ariaCurrentWhenActive="page">Dashboard</a>
        <a routerLink="/admin/tools" routerLinkActive="active" ariaCurrentWhenActive="page">AI Tools</a>
        <a routerLink="/admin/categories" routerLinkActive="active" ariaCurrentWhenActive="page">Categories</a>
        <a routerLink="/admin/acquisition" routerLinkActive="active" ariaCurrentWhenActive="page">Acquisition</a>
        <a routerLink="/admin/review" routerLinkActive="active" ariaCurrentWhenActive="page">Review &amp; Approval</a>
        <a routerLink="/admin/publication" routerLinkActive="active" ariaCurrentWhenActive="page">Publication</a>
      </nav>
      <div class="admin-nav-actions">
        <a routerLink="/">View Public Site</a>
        <button type="button" [disabled]="loggingOut()" (click)="logout()">
          {{ loggingOut() ? 'Logging out…' : 'Logout' }}
        </button>
      </div>
    </aside>
  `,
  styles: `
    .admin-nav { padding: 1.5rem; border: 1px solid #e4e8f0; border-radius: 1rem; background: #fff; }
    .admin-nav h2 { margin: 0 0 1rem; font-size: 1rem; }
    .admin-nav nav { display: grid; gap: .35rem; }
    .admin-nav a,
    .admin-nav button {
      padding: .65rem .75rem;
      border-radius: .6rem;
      color: #596273;
      text-decoration: none;
      font: inherit;
      text-align: left;
      background: transparent;
      border: 0;
      cursor: pointer;
    }
    .admin-nav .active { background: #eef0f8; color: #344eaa; font-weight: 650; }
    .admin-nav-actions {
      display: grid;
      gap: .35rem;
      margin-top: 1rem;
      padding-top: 1rem;
      border-top: 1px solid #e4e8f0;
    }
    .admin-nav button:disabled { opacity: .6; cursor: not-allowed; }
    @media (max-width: 800px) {
      .admin-nav nav,
      .admin-nav-actions { grid-template-columns: repeat(2, minmax(0, 1fr)); }
    }
  `,
})
export class AdminNav {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  readonly loggingOut = signal(false);

  async logout(): Promise<void> {
    if (this.loggingOut()) return;
    this.loggingOut.set(true);
    try {
      await this.auth.logout();
      await this.router.navigateByUrl('/login');
    } finally {
      this.loggingOut.set(false);
    }
  }
}
