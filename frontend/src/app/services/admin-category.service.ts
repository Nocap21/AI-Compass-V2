import { HttpClient, HttpContext, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { AUTHENTICATED_API_REQUEST } from '../auth/auth-http-context';
import { API_BASE_URL } from '../config/api.config';
import type { AdminCategory, AdminCategoryRequest } from '../models/admin-category';

@Injectable({ providedIn: 'root' })
export class AdminCategoryService {
  private readonly http = inject(HttpClient);
  private readonly endpoint = `${API_BASE_URL}/admin/categories`;
  private readonly context = new HttpContext().set(AUTHENTICATED_API_REQUEST, true);

  list(search: string): Observable<AdminCategory[]> {
    const term = search.trim();
    const params = term ? new HttpParams().set('search', term) : new HttpParams();
    return this.http.get<AdminCategory[]>(this.endpoint, { params, context: this.context });
  }

  get(id: number): Observable<AdminCategory> {
    return this.http.get<AdminCategory>(`${this.endpoint}/${id}`, { context: this.context });
  }

  create(request: AdminCategoryRequest): Observable<AdminCategory> {
    return this.http.post<AdminCategory>(this.endpoint, request, { context: this.context });
  }

  update(id: number, request: AdminCategoryRequest): Observable<AdminCategory> {
    return this.http.put<AdminCategory>(`${this.endpoint}/${id}`, request, { context: this.context });
  }
}
