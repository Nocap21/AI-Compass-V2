import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AUTHENTICATED_API_REQUEST } from '../../auth/auth-http-context';
import { API_BASE_URL } from '../../config/api.config';
import { AdminDashboard } from './admin-dashboard';

describe('AdminDashboard', () => {
  let fixture: ComponentFixture<AdminDashboard>;
  let requests: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AdminDashboard],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    requests = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(AdminDashboard);
    fixture.detectChanges();
  });

  afterEach(() => requests.verify());

  it('shows loading, then confirmed access after the protected endpoint responds', () => {
    expect(fixture.nativeElement.textContent).toContain('Checking administrator access');
    const request = requests.expectOne(`${API_BASE_URL}/admin/access`);
    expect(request.request.method).toBe('GET');
    expect(request.request.context.get(AUTHENTICATED_API_REQUEST)).toBe(true);
    request.flush({ accessGranted: true });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Administrator access confirmed');
  });

  it('shows an error when administrator access cannot be verified', () => {
    requests.expectOne(`${API_BASE_URL}/admin/access`).flush({}, { status: 503, statusText: 'Unavailable' });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[role="alert"]').textContent).toContain('could not be verified');
  });
});
