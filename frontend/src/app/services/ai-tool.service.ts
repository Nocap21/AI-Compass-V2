import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { API_BASE_URL } from '../config/api.config';
import type { ToolDetail } from '../models/tool-detail';
import type { ToolListItem } from '../models/tool-list-item';
import type { ToolListQuery } from '../models/tool-list-query';
import type { PagedResponse } from '../models/paged-response';

@Injectable({
  providedIn: 'root',
})
export class AiToolService {
  private readonly http = inject(HttpClient);

  getTools(query: ToolListQuery = {}): Observable<PagedResponse<ToolListItem>> {
    let params = new HttpParams()
      .set('page', query.page ?? 1)
      .set('pageSize', query.pageSize ?? 20)
      .set('sortBy', query.sortBy ?? 'name')
      .set('sortDirection', query.sortDirection ?? 'asc');

    const search = query.search?.trim();
    if (search) {
      params = params.set('search', search);
    }

    if (query.categoryId != null) {
      params = params.set('categoryId', query.categoryId);
    }

    return this.http.get<PagedResponse<ToolListItem>>(`${API_BASE_URL}/tools`, { params });
  }

  getToolBySlug(slug: string): Observable<ToolDetail> {
    return this.http.get<ToolDetail>(`${API_BASE_URL}/tools/${encodeURIComponent(slug)}`);
  }
}
