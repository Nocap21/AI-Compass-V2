import { Component } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';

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
    </aside>
  `,
  styles: `
    .admin-nav { padding: 1.5rem; border: 1px solid #e4e8f0; border-radius: 1rem; background: #fff; }
    .admin-nav h2 { margin: 0 0 1rem; font-size: 1rem; }
    .admin-nav nav { display: grid; gap: .35rem; }
    .admin-nav a { padding: .65rem .75rem; border-radius: .6rem; color: #596273; text-decoration: none; }
    .admin-nav .active { background: #eef0f8; color: #344eaa; font-weight: 650; }
    @media (max-width: 800px) { .admin-nav nav { grid-template-columns: repeat(2, minmax(0, 1fr)); } }
  `,
})
export class AdminNav {}
