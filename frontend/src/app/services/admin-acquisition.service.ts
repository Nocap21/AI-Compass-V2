import { HttpClient, HttpContext, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { AUTHENTICATED_API_REQUEST } from '../auth/auth-http-context';
import { API_BASE_URL } from '../config/api.config';
import type {
  AdminAcquisitionJob,
  AdminAcquisitionJobDetail,
  AdminAcquisitionJobQuery,
  AdminAcquisitionSource,
  AdminAcquisitionSourceRequest,
  AdminBulkUrlSubmitRequest,
} from '../models/admin-acquisition';
import type { PagedResponse } from '../models/paged-response';

@Injectable({ providedIn: 'root' })
export class AdminAcquisitionService {
  private readonly http = inject(HttpClient);
  private readonly endpoint = `${API_BASE_URL}/admin/acquisition`;
  private readonly context = new HttpContext().set(AUTHENTICATED_API_REQUEST, true);

  getSources(): Observable<AdminAcquisitionSource[]> {
    return this.http.get<AdminAcquisitionSource[]>(`${this.endpoint}/sources`, { context: this.context });
  }

  createSource(request: AdminAcquisitionSourceRequest): Observable<AdminAcquisitionSource> {
    return this.http.post<AdminAcquisitionSource>(`${this.endpoint}/sources`, request, { context: this.context });
  }

  updateSource(id: number, request: AdminAcquisitionSourceRequest): Observable<AdminAcquisitionSource> {
    return this.http.put<AdminAcquisitionSource>(`${this.endpoint}/sources/${id}`, request, { context: this.context });
  }

  runSource(id: number): Observable<AdminAcquisitionJob> {
    return this.http.post<AdminAcquisitionJob>(`${this.endpoint}/sources/${id}/run`, {}, { context: this.context });
  }

  submitBulkUrls(request: AdminBulkUrlSubmitRequest): Observable<AdminAcquisitionJob> {
    return this.http.post<AdminAcquisitionJob>(`${this.endpoint}/bulk-urls`, request, { context: this.context });
  }

  getJobs(query: AdminAcquisitionJobQuery): Observable<PagedResponse<AdminAcquisitionJob>> {
    let params = new HttpParams().set('page', query.page).set('pageSize', query.pageSize);
    if (query.status) params = params.set('status', query.status);
    if (query.jobType) params = params.set('jobType', query.jobType);
    if (query.sourceId != null) params = params.set('sourceId', query.sourceId);
    return this.http.get<PagedResponse<AdminAcquisitionJob>>(`${this.endpoint}/jobs`, {
      params,
      context: this.context,
    });
  }

  getJob(id: string): Observable<AdminAcquisitionJobDetail> {
    return this.http.get<AdminAcquisitionJobDetail>(`${this.endpoint}/jobs/${id}`, { context: this.context });
  }

  cancelJob(id: string): Observable<AdminAcquisitionJob> {
    return this.http.post<AdminAcquisitionJob>(`${this.endpoint}/jobs/${id}/cancel`, {}, { context: this.context });
  }
}
