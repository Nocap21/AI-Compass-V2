import { HttpClient, HttpContext, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { AUTHENTICATED_API_REQUEST } from '../auth/auth-http-context';
import { API_BASE_URL } from '../config/api.config';
import type {
  AdminAiTool,
  AdminAiToolDetail,
  AdminAiToolRequest,
  AdminToolQuery,
} from '../models/admin-ai-tool';
import type { PagedResponse } from '../models/paged-response';

@Injectable({ providedIn: 'root' })
export class AdminAiToolService {
  private readonly http = inject(HttpClient);
  private readonly endpoint = `${API_BASE_URL}/admin/tools`;
  private readonly context = new HttpContext().set(AUTHENTICATED_API_REQUEST, true);

  list(query: AdminToolQuery): Observable<PagedResponse<AdminAiTool>> {
    let params = new HttpParams().set('page', query.page).set('pageSize', query.pageSize);
    if (query.search.trim()) params = params.set('search', query.search.trim());
    if (query.verificationStatus) params = params.set('verificationStatus', query.verificationStatus);
    if (query.approvalStatus) params = params.set('approvalStatus', query.approvalStatus);
    if (query.isPublished) params = params.set('isPublished', query.isPublished);
    if (query.acquisitionMethod) params = params.set('acquisitionMethod', query.acquisitionMethod);
    if (query.sourceId != null) params = params.set('sourceId', query.sourceId);
    if (query.sortBy) params = params.set('sortBy', query.sortBy);
    if (query.sortDirection) params = params.set('sortDirection', query.sortDirection);
    return this.http.get<PagedResponse<AdminAiTool>>(this.endpoint, { params, context: this.context });
  }

  get(id: number): Observable<AdminAiToolDetail> {
    return this.http.get<AdminAiToolDetail>(`${this.endpoint}/${id}`, { context: this.context });
  }

  create(request: AdminAiToolRequest): Observable<AdminAiTool> {
    return this.http.post<AdminAiTool>(this.endpoint, request, { context: this.context });
  }

  update(id: number, request: AdminAiToolRequest): Observable<AdminAiTool> {
    return this.http.put<AdminAiTool>(`${this.endpoint}/${id}`, request, { context: this.context });
  }

  verify(id: number): Observable<AdminAiTool> { return this.transition(id, 'verification/verify'); }
  rejectVerification(id: number): Observable<AdminAiTool> { return this.transition(id, 'verification/reject'); }
  reopenVerification(id: number): Observable<AdminAiTool> { return this.transition(id, 'verification/reopen'); }
  approve(id: number): Observable<AdminAiTool> { return this.transition(id, 'approval/approve'); }
  rejectApproval(id: number): Observable<AdminAiTool> { return this.transition(id, 'approval/reject'); }
  reopenApproval(id: number): Observable<AdminAiTool> { return this.transition(id, 'approval/reopen'); }
  publish(id: number): Observable<AdminAiTool> { return this.transition(id, 'publication/publish'); }
  unpublish(id: number): Observable<AdminAiTool> { return this.transition(id, 'publication/unpublish'); }

  private transition(id: number, action: string): Observable<AdminAiTool> {
    return this.http.post<AdminAiTool>(`${this.endpoint}/${id}/${action}`, {}, { context: this.context });
  }
}
