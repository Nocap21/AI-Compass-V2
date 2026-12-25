import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { AuthService } from '../../auth/auth.service';
import type { AdminAcquisitionJob, AdminAcquisitionJobDetail, AdminAcquisitionSource } from '../../models/admin-acquisition';
import { AdminAcquisitionService } from '../../services/admin-acquisition.service';
import { AdminAcquisition } from './admin-acquisition';

describe('AdminAcquisition', () => {
  let fixture: ComponentFixture<AdminAcquisition>;
  let api: {
    getSources: ReturnType<typeof vi.fn>;
    createSource: ReturnType<typeof vi.fn>;
    updateSource: ReturnType<typeof vi.fn>;
    runSource: ReturnType<typeof vi.fn>;
    submitBulkUrls: ReturnType<typeof vi.fn>;
    getJobs: ReturnType<typeof vi.fn>;
    getJob: ReturnType<typeof vi.fn>;
    cancelJob: ReturnType<typeof vi.fn>;
  };

  const source: AdminAcquisitionSource = {
    id: 1,
    name: 'AI Feed',
    sourceType: 'Rss',
    baseUrl: 'https://feed.example.com/rss.xml',
    isActive: true,
    isScheduled: false,
    scheduleIntervalMinutes: null,
    nextRunAt: null,
    adapterKey: null,
    configurationJson: null,
    createdAt: '2026-01-01T00:00:00Z',
    lastCheckedAt: null,
    lastSuccessAt: null,
    consecutiveFailures: 0,
    lastErrorSummary: null,
  };

  const job: AdminAcquisitionJob = {
    id: 'job-123',
    sourceId: 1,
    sourceName: 'AI Feed',
    jobType: 'RssFeed',
    triggerType: 'Manual',
    status: 'Pending',
    attemptCount: 0,
    discoveredCount: 1,
    processedCount: 1,
    createdCount: 1,
    duplicateCount: 0,
    invalidCount: 0,
    failedCount: 0,
    cancellationRequested: false,
    createdAt: '2026-01-01T00:00:00Z',
    startedAt: null,
    completedAt: null,
    lastErrorSummary: null,
  };

  const detail: AdminAcquisitionJobDetail = {
    job,
    items: [
      {
        id: 10,
        rawUrl: 'https://tool.example.com',
        normalizedUrl: 'https://tool.example.com',
        externalReferenceId: 'ref-1',
        outcome: 'Created',
        aiToolId: 42,
        httpStatusCode: 200,
        errorCode: null,
        message: 'Candidate saved as pending review.',
        createdAt: '2026-01-01T00:00:00Z',
        processedAt: '2026-01-01T00:01:00Z',
      },
    ],
  };

  beforeEach(async () => {
    api = {
      getSources: vi.fn(() => of([source])),
      createSource: vi.fn(() => of(source)),
      updateSource: vi.fn(() => of(source)),
      runSource: vi.fn(() => of(job)),
      submitBulkUrls: vi.fn(() => of(job)),
      getJobs: vi.fn(() => of({ items: [job], page: 1, pageSize: 10, totalCount: 1, totalPages: 1 })),
      getJob: vi.fn(() => of(detail)),
      cancelJob: vi.fn(() => of({ ...job, status: 'Cancelled' })),
    };

    await TestBed.configureTestingModule({
      imports: [AdminAcquisition],
      providers: [
        provideRouter([]),
        { provide: AdminAcquisitionService, useValue: api },
        { provide: AuthService, useValue: { logout: vi.fn().mockResolvedValue(true) } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(AdminAcquisition);
    fixture.detectChanges();
  });

  it('renders sources and jobs, runs a source, and inspects job items with review link', () => {
    expect(fixture.nativeElement.textContent).toContain('AI Feed');
    expect(fixture.nativeElement.textContent).toContain('RssFeed');

    fixture.componentInstance.runSource(source);
    expect(api.runSource).toHaveBeenCalledWith(1);

    fixture.componentInstance.viewJob(job);
    fixture.detectChanges();
    expect(api.getJob).toHaveBeenCalledWith('job-123');
    expect(fixture.nativeElement.textContent).toContain('Review tool #42');
  });

  it('validates bulk URLs and submits valid batches', () => {
    fixture.componentInstance.bulkUrlsText.set('not-a-url');
    fixture.componentInstance.submitBulkUrls();
    expect(api.submitBulkUrls).not.toHaveBeenCalled();
    expect(fixture.componentInstance.bulkError()).toContain('Invalid URL format');

    fixture.componentInstance.bulkUrlsText.set('https://tool.example.com');
    fixture.componentInstance.submitBulkUrls();
    expect(api.submitBulkUrls).toHaveBeenCalledWith({ urls: ['https://tool.example.com'] });
  });

  it('handles source loading errors', () => {
    api.getSources.mockReturnValueOnce(throwError(() => new Error('offline')));
    fixture.componentInstance.loadSources();
    expect(fixture.componentInstance.sourcesError()).toContain('could not be loaded');
  });

  it('displays ValidationProblemDetails field errors and resets savingSource after API failure', () => {
    api.createSource.mockReturnValueOnce(
      throwError(
        () =>
          new HttpErrorResponse({
            status: 400,
            error: {
              title: 'One or more validation errors occurred.',
              errors: {
                BaseUrl: ['BaseUrl must use a public HTTP or HTTPS host.'],
              },
            },
          })
      )
    );

    const component = fixture.componentInstance;
    component.startCreateSource();
    component.sourceForm.patchValue({
      name: 'Test Source',
      sourceType: 'Rss',
      baseUrl: 'https://feed.example.test/rss.xml',
    });
    component.saveSource();
    fixture.detectChanges();

    expect(component.savingSource()).toBe(false);
    expect(component.sourceFormError()).toBe('BaseUrl must use a public HTTP or HTTPS host.');
  });

  it('shows inline validation messages for scheduleIntervalMinutes and GitHubDataset configurationJson', () => {
    const component = fixture.componentInstance;
    component.startCreateSource();
    component.sourceForm.patchValue({
      name: 'GitHub Source',
      sourceType: 'GitHubDataset',
      baseUrl: 'https://github.example.test/repo',
      isScheduled: true,
      scheduleIntervalMinutes: 0,
      configurationJson: '{invalid-json',
    });
    component.sourceForm.markAllAsTouched();
    fixture.detectChanges();

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Schedule interval must be between 1 and 525,600 minutes.');
    expect(text).toContain('Configuration JSON must be valid JSON.');
  });

  it('accepts 200 bulk URLs and rejects 201 bulk URLs client-side without an API call', () => {
    const component = fixture.componentInstance;
    const urls200 = Array.from({ length: 200 }, (_, i) => `https://tool-${i}.example.test/app`);
    component.bulkUrlsText.set(urls200.join('\n'));
    component.submitBulkUrls();
    expect(api.submitBulkUrls).toHaveBeenCalledTimes(1);

    api.submitBulkUrls.mockClear();
    const urls201 = Array.from({ length: 201 }, (_, i) => `https://tool-${i}.example.test/app`);
    component.bulkUrlsText.set(urls201.join('\n'));
    component.submitBulkUrls();
    fixture.detectChanges();

    expect(api.submitBulkUrls).not.toHaveBeenCalled();
    expect(component.bulkError()).toContain('maximum of 200 URLs');
  });

  it('renders job item truncation notice only when itemsTruncated is true', () => {
    const component = fixture.componentInstance;
    component.viewJob(job);
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).not.toContain('Showing the first');

    api.getJob.mockReturnValueOnce(
      of({
        ...detail,
        totalItemCount: 650,
        itemsTruncated: true,
      })
    );
    component.viewJob(job);
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Showing the first 1 of 650 recorded items.');
  });
});
