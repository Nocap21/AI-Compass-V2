import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AUTHENTICATED_API_REQUEST } from '../auth/auth-http-context';
import { API_BASE_URL } from '../config/api.config';
import { AdminCategoryService } from './admin-category.service';

describe('AdminCategoryService', () => {
  let service: AdminCategoryService;
  let requests: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    service = TestBed.inject(AdminCategoryService);
    requests = TestBed.inject(HttpTestingController);
  });
  afterEach(() => requests.verify());

  it('searches admin categories through the protected endpoint', () => {
    service.list(' writing ').subscribe();
    const request = requests.expectOne(`${API_BASE_URL}/admin/categories?search=writing`);
    expect(request.request.context.get(AUTHENTICATED_API_REQUEST)).toBe(true);
    request.flush([]);
  });

  it('creates and updates category metadata', () => {
    const body = { name: 'Writing', description: null };
    service.create(body).subscribe();
    const create = requests.expectOne(`${API_BASE_URL}/admin/categories`);
    expect(create.request.method).toBe('POST');
    create.flush({});
    service.update(9, body).subscribe();
    const update = requests.expectOne(`${API_BASE_URL}/admin/categories/9`);
    expect(update.request.method).toBe('PUT');
    update.flush({});
  });
});
