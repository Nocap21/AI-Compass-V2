import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AUTHENTICATED_API_REQUEST } from '../auth/auth-http-context';
import { API_BASE_URL } from '../config/api.config';
import { AdminAiToolService } from './admin-ai-tool.service';

describe('AdminAiToolService', () => {
  let service: AdminAiToolService;
  let requests: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    service = TestBed.inject(AdminAiToolService);
    requests = TestBed.inject(HttpTestingController);
  });
  afterEach(() => requests.verify());

  it('passes search and lifecycle filters to the all-records endpoint with authenticated context', () => {
    service.list({ page: 2, pageSize: 10, search: 'voice', verificationStatus: 'Pending', approvalStatus: 'Approved', isPublished: 'false' }).subscribe();
    const request = requests.expectOne((req) => req.url === `${API_BASE_URL}/admin/tools`);
    expect(request.request.params.get('search')).toBe('voice');
    expect(request.request.params.get('verificationStatus')).toBe('Pending');
    expect(request.request.params.get('approvalStatus')).toBe('Approved');
    expect(request.request.params.get('isPublished')).toBe('false');
    expect(request.request.context.get(AUTHENTICATED_API_REQUEST)).toBe(true);
    request.flush({ items: [], page: 2, pageSize: 10, totalCount: 0, totalPages: 0 });
  });

  it('creates and updates tool metadata using the protected API', () => {
    const body = { name: 'Tool', shortDescription: 'Description', description: null, officialUrl: 'https://tool.example', logoUrl: null, categoryId: null };
    service.create(body).subscribe();
    const create = requests.expectOne(`${API_BASE_URL}/admin/tools`);
    expect(create.request.method).toBe('POST');
    expect(create.request.body).toEqual(body);
    create.flush({});
    service.update(7, body).subscribe();
    const update = requests.expectOne(`${API_BASE_URL}/admin/tools/7`);
    expect(update.request.method).toBe('PUT');
    update.flush({});
  });

  it('posts each explicit lifecycle action to its protected transition route', () => {
    const actions = [
      ['verify', 'verification/verify'], ['rejectVerification', 'verification/reject'],
      ['reopenVerification', 'verification/reopen'], ['approve', 'approval/approve'],
      ['rejectApproval', 'approval/reject'], ['reopenApproval', 'approval/reopen'],
      ['publish', 'publication/publish'], ['unpublish', 'publication/unpublish'],
    ] as const;
    for (const [method, route] of actions) {
      service[method](12).subscribe();
      const request = requests.expectOne(`${API_BASE_URL}/admin/tools/12/${route}`);
      expect(request.request.method).toBe('POST');
      expect(request.request.context.get(AUTHENTICATED_API_REQUEST)).toBe(true);
      request.flush({});
    }
  });
});
