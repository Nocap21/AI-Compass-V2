import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AUTHENTICATED_API_REQUEST } from '../auth/auth-http-context';
import { API_BASE_URL } from '../config/api.config';
import { AdminAcquisitionService } from './admin-acquisition.service';

describe('AdminAcquisitionService', () => {
  let service: AdminAcquisitionService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(AdminAcquisitionService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpMock.verify());

  it('fetches sources, runs a source, submits bulk URLs, and queries/cancels jobs', () => {
    service.getSources().subscribe();
    const sourcesReq = httpMock.expectOne(`${API_BASE_URL}/admin/acquisition/sources`);
    expect(sourcesReq.request.method).toBe('GET');
    expect(sourcesReq.request.context.get(AUTHENTICATED_API_REQUEST)).toBe(true);
    sourcesReq.flush([]);

    service.runSource(7).subscribe();
    const runReq = httpMock.expectOne(`${API_BASE_URL}/admin/acquisition/sources/7/run`);
    expect(runReq.request.method).toBe('POST');
    runReq.flush({});

    service.submitBulkUrls({ urls: ['https://example.com/tool'] }).subscribe();
    const bulkReq = httpMock.expectOne(`${API_BASE_URL}/admin/acquisition/bulk-urls`);
    expect(bulkReq.request.method).toBe('POST');
    expect(bulkReq.request.body).toEqual({ urls: ['https://example.com/tool'] });
    bulkReq.flush({});

    service.getJobs({ page: 2, pageSize: 10, status: 'Completed', jobType: 'BulkUrls', sourceId: 3 }).subscribe();
    const jobsReq = httpMock.expectOne(
      `${API_BASE_URL}/admin/acquisition/jobs?page=2&pageSize=10&status=Completed&jobType=BulkUrls&sourceId=3`
    );
    expect(jobsReq.request.method).toBe('GET');
    jobsReq.flush({ items: [], page: 2, pageSize: 10, totalCount: 0, totalPages: 0 });

    service.cancelJob('job-1').subscribe();
    const cancelReq = httpMock.expectOne(`${API_BASE_URL}/admin/acquisition/jobs/job-1/cancel`);
    expect(cancelReq.request.method).toBe('POST');
    cancelReq.flush({});
  });
});
