import { HttpClient, HttpContext } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { API_BASE_URL } from '../../config/api.config';
import { AUTHENTICATED_API_REQUEST } from '../../auth/auth-http-context';
import { AdminNav } from '../../layout/admin-nav/admin-nav';

@Component({
  selector: 'app-admin-dashboard',
  imports: [AdminNav],
  templateUrl: './admin-dashboard.html',
  styleUrl: './admin-dashboard.scss',
})
export class AdminDashboard {
  private readonly http = inject(HttpClient);
  readonly loading = signal(true);
  readonly accessGranted = signal(false);
  readonly error = signal(false);
  readonly sections = ['Dashboard', 'AI Tools', 'Categories', 'Review & Approval', 'Publication'];

  constructor() {
    this.http.get<{ accessGranted: boolean }>(`${API_BASE_URL}/admin/access`, {
      context: new HttpContext().set(AUTHENTICATED_API_REQUEST, true),
    }).subscribe({
      next: (result) => { this.accessGranted.set(result.accessGranted); this.loading.set(false); },
      error: () => { this.error.set(true); this.loading.set(false); },
    });
  }
}
