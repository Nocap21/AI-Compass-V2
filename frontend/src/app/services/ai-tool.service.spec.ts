import { provideHttpClient } from '@angular/common/http';
import { HttpErrorResponse } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { API_BASE_URL } from '../config/api.config';
import type { PagedResponse } from '../models/paged-response';
import type { ToolDetail } from '../models/tool-detail';
import type { ToolListItem } from '../models/tool-list-item';
import { AiToolService } from './ai-tool.service';

describe('AiToolService', () => {
  let service: AiToolService;
  let httpTestingController: HttpTestingController;

  const category = { id: 7, name: 'Writing', slug: 'writing', description: null };
  const tool: ToolListItem = {
    id: 11,
    name: 'Word Helper',
    slug: 'word-helper',
    shortDescription: 'A writing assistant.',
    officialUrl: 'https://example.test/',
    logoUrl: null,
    category,
    createdAt: '2026-01-02T03:04:05+00:00',
  };

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(AiToolService);
    httpTestingController = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpTestingController.verify());

  it('requests the list endpoint with defaults and supplied query parameters', () => {
    service.getTools({ search: ' write ', categoryId: 7 }).subscribe();

    const request = httpTestingController.expectOne((req) => req.url === `${API_BASE_URL}/tools`);
    expect(request.request.method).toBe('GET');
    expect(request.request.params.keys().sort()).toEqual(
      ['categoryId', 'page', 'pageSize', 'search', 'sortBy', 'sortDirection'].sort(),
    );
    expect(request.request.params.get('page')).toBe('1');
    expect(request.request.params.get('pageSize')).toBe('20');
    expect(request.request.params.get('search')).toBe('write');
    expect(request.request.params.get('categoryId')).toBe('7');
    expect(request.request.params.get('sortBy')).toBe('name');
    expect(request.request.params.get('sortDirection')).toBe('asc');
    request.flush({ items: [tool], page: 1, pageSize: 20, totalCount: 1, totalPages: 1 });
  });

  it('omits unset optional parameters and returns the paged response', () => {
    const response: PagedResponse<ToolListItem> = {
      items: [tool], page: 2, pageSize: 10, totalCount: 12, totalPages: 2,
    };
    let received: PagedResponse<ToolListItem> | undefined;

    service.getTools({ page: 2, pageSize: 10, search: '  ', categoryId: null }).subscribe((value) => {
      received = value;
    });

    const request = httpTestingController.expectOne((req) => req.url === `${API_BASE_URL}/tools`);
    expect(request.request.params.get('search')).toBeNull();
    expect(request.request.params.get('categoryId')).toBeNull();
    request.flush(response);
    expect(received).toEqual(response);
  });

  it('requests tool details by encoded slug', () => {
    const detail: ToolDetail = { ...tool, description: 'Full description.' };
    let received: ToolDetail | undefined;

    service.getToolBySlug('word helper').subscribe((value) => (received = value));

    const request = httpTestingController.expectOne(`${API_BASE_URL}/tools/word%20helper`);
    expect(request.request.method).toBe('GET');
    request.flush(detail);
    expect(received).toEqual(detail);
  });

  it('propagates HTTP errors', () => {
    let receivedError: HttpErrorResponse | undefined;
    service.getTools().subscribe({ error: (error: HttpErrorResponse) => (receivedError = error) });

    httpTestingController.expectOne(
      `${API_BASE_URL}/tools?page=1&pageSize=20&sortBy=name&sortDirection=asc`,
    ).flush(
      { title: 'Unavailable' },
      { status: 503, statusText: 'Service Unavailable' },
    );
    expect(receivedError?.status).toBe(503);
  });
});
