import { provideHttpClient } from '@angular/common/http';
import { HttpErrorResponse } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { API_BASE_URL } from '../config/api.config';
import type { PagedResponse } from '../models/paged-response';
import type { ToolDetail } from '../models/tool-detail';
import type { ToolListItem } from '../models/tool-list-item';
import type { ToolMatchResponse } from '../models/tool-match';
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

  it('selects and orders the six featured tools from the public catalog response', () => {
    const catalog: ToolListItem[] = [
      { ...tool, id: 1, name: 'Other Tool', slug: 'other-tool' },
      { ...tool, id: 2, name: 'Midjourney', slug: 'midjourney' },
      { ...tool, id: 3, name: 'Perplexity AI', slug: 'perplexity-ai' },
      { ...tool, id: 4, name: 'Google Gemini', slug: 'google-gemini' },
      { ...tool, id: 5, name: 'GitHub Copilot', slug: 'github' },
      { ...tool, id: 6, name: 'Claude', slug: 'claude' },
      { ...tool, id: 7, name: 'ChatGPT', slug: 'chatgpt' },
    ];
    let featured: ToolListItem[] | undefined;

    service.getFeaturedTools().subscribe((items) => (featured = items));

    const request = httpTestingController.expectOne(
      `${API_BASE_URL}/tools?page=1&pageSize=100&sortBy=name&sortDirection=asc`,
    );
    request.flush({ items: catalog, page: 1, pageSize: 100, totalCount: catalog.length, totalPages: 1 });

    expect(featured?.map((item) => item.name)).toEqual([
      'ChatGPT',
      'Claude',
      'Google Gemini',
      'Perplexity AI',
      'GitHub Copilot',
      'Midjourney',
    ]);
  });

  it('queries missing featured tools across additional catalog pages when totalPages > 1', () => {
    let featured: ToolListItem[] | undefined;

    service.getFeaturedTools().subscribe((items) => (featured = items));

    const firstPage = httpTestingController.expectOne(
      `${API_BASE_URL}/tools?page=1&pageSize=100&sortBy=name&sortDirection=asc`,
    );
    firstPage.flush({
      items: [
        { ...tool, id: 10, name: 'ChatGPT', slug: 'chatgpt' },
        { ...tool, id: 8, name: 'GitHub Copilot', slug: 'github' },
        { ...tool, id: 11, name: 'Midjourney', slug: 'midjourney' },
        { ...tool, id: 9, name: 'Perplexity AI', slug: 'perplexity-ai' },
      ],
      page: 1,
      pageSize: 100,
      totalCount: 150,
      totalPages: 2,
    });

    const claudeReq = httpTestingController.expectOne(
      `${API_BASE_URL}/tools?page=1&pageSize=20&sortBy=name&sortDirection=asc&search=Claude`,
    );
    const geminiReq = httpTestingController.expectOne(
      `${API_BASE_URL}/tools?page=1&pageSize=20&sortBy=name&sortDirection=asc&search=Gemini`,
    );
    claudeReq.flush({
      items: [{ ...tool, id: 12, name: 'Claude', slug: 'claude' }],
      page: 1,
      pageSize: 20,
      totalCount: 1,
      totalPages: 1,
    });
    geminiReq.flush({
      items: [],
      page: 1,
      pageSize: 20,
      totalCount: 0,
      totalPages: 0,
    });

    expect(featured?.map((item) => item.name)).toEqual([
      'ChatGPT',
      'Claude',
      'Perplexity AI',
      'GitHub Copilot',
      'Midjourney',
    ]);
  });

  it('posts public tool match queries to /api/tools/match and returns matched items', () => {
    const mockResponse: ToolMatchResponse = {
      query: 'write professional emails',
      items: [
        {
          id: 11,
          name: 'Word Helper',
          slug: 'word-helper',
          shortDescription: 'A writing assistant.',
          officialUrl: 'https://example.test/',
          logoUrl: null,
          category,
          matchedUseCases: ['Writing'],
          matchReasons: ['Matches use case: Writing', 'Category: Writing'],
        },
      ],
    };
    let received: ToolMatchResponse | undefined;

    service.matchTools('write professional emails').subscribe((value) => (received = value));

    const request = httpTestingController.expectOne(`${API_BASE_URL}/tools/match`);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ query: 'write professional emails' });
    expect(request.request.headers.has('Authorization')).toBe(false);
    request.flush(mockResponse);
    expect(received).toEqual(mockResponse);
  });

  it('propagates HTTP errors from matchTools', () => {
    let receivedError: HttpErrorResponse | undefined;
    service.matchTools('write emails').subscribe({
      error: (error: HttpErrorResponse) => (receivedError = error),
    });

    httpTestingController
      .expectOne(`${API_BASE_URL}/tools/match`)
      .flush({ title: 'Too Many Requests' }, { status: 429, statusText: 'Too Many Requests' });
    expect(receivedError?.status).toBe(429);
  });
});
