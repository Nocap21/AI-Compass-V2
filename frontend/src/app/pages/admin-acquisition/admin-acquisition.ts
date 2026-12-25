import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormBuilder, FormsModule, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AdminNav } from '../../layout/admin-nav/admin-nav';
import type {
  AcquisitionSourceType,
  AdminAcquisitionJob,
  AdminAcquisitionJobDetail,
  AdminAcquisitionSource,
  AdminAcquisitionSourceRequest,
} from '../../models/admin-acquisition';
import { AdminAcquisitionService } from '../../services/admin-acquisition.service';
import { extractAdminApiError } from '../../services/admin-error';

@Component({
  selector: 'app-admin-acquisition',
  imports: [AdminNav, DatePipe, FormsModule, ReactiveFormsModule, RouterLink],
  templateUrl: './admin-acquisition.html',
  styleUrl: './admin-acquisition.scss',
})
export class AdminAcquisition {
  private readonly fb = inject(FormBuilder);
  private readonly api = inject(AdminAcquisitionService);

  readonly sources = signal<AdminAcquisitionSource[]>([]);
  readonly sourcesLoading = signal(false);
  readonly sourcesError = signal<string | null>(null);
  readonly sourceFormVisible = signal(false);
  readonly editingSourceId = signal<number | null>(null);
  readonly savingSource = signal(false);
  readonly runningSourceId = signal<number | null>(null);
  readonly sourceFormError = signal<string | null>(null);

  readonly bulkUrlsText = signal('');
  readonly bulkSubmitting = signal(false);
  readonly bulkError = signal<string | null>(null);
  readonly maxBulkUrls = 200;

  readonly jobs = signal<AdminAcquisitionJob[]>([]);
  readonly jobsLoading = signal(false);
  readonly jobsError = signal<string | null>(null);
  readonly jobPage = signal(1);
  readonly jobPageSize = 10;
  readonly jobTotalCount = signal(0);
  readonly jobTotalPages = signal(0);
  readonly jobStatusFilter = signal('');
  readonly jobTypeFilter = signal('');
  readonly jobSourceFilter = signal<number | null>(null);

  readonly selectedJobDetail = signal<AdminAcquisitionJobDetail | null>(null);
  readonly jobDetailLoading = signal(false);
  readonly jobDetailError = signal<string | null>(null);
  readonly cancellingJobId = signal<string | null>(null);

  readonly notice = signal<string | null>(null);

  readonly sourceTypes: AcquisitionSourceType[] = ['Rss', 'Sitemap', 'GitHubDataset'];
  readonly jobStatuses = ['Pending', 'Processing', 'Completed', 'CompletedWithErrors', 'Failed', 'Cancelled'];
  readonly jobTypes = ['BulkUrls', 'RssFeed', 'Sitemap', 'GitHubDataset'];

  readonly sourceForm = this.fb.group({
    name: ['', [Validators.required, Validators.pattern(/\S/), Validators.maxLength(200)]],
    sourceType: ['Rss' as AcquisitionSourceType, [Validators.required]],
    baseUrl: ['', [Validators.required, Validators.maxLength(2048), Validators.pattern(/^https?:\/\/[^\s]+$/i)]],
    isActive: [true],
    isScheduled: [false],
    scheduleIntervalMinutes: [null as number | null, [Validators.min(1), Validators.max(525600)]],
    adapterKey: ['', [Validators.maxLength(64)]],
    configurationJson: [''],
  });

  constructor() {
    this.loadSources();
    this.loadJobs();
  }

  loadSources(): void {
    this.sourcesLoading.set(true);
    this.sourcesError.set(null);
    this.api.getSources().subscribe({
      next: (sources) => {
        this.sources.set(sources);
        this.sourcesLoading.set(false);
      },
      error: (err: unknown) => {
        this.sourcesError.set(extractAdminApiError(err, 'Acquisition sources could not be loaded.'));
        this.sourcesLoading.set(false);
      },
    });
  }

  startCreateSource(): void {
    this.editingSourceId.set(null);
    this.sourceFormError.set(null);
    this.notice.set(null);
    this.sourceForm.reset({
      name: '',
      sourceType: 'Rss',
      baseUrl: '',
      isActive: true,
      isScheduled: false,
      scheduleIntervalMinutes: null,
      adapterKey: '',
      configurationJson: '',
    });
    this.sourceFormVisible.set(true);
  }

  editSource(source: AdminAcquisitionSource): void {
    this.editingSourceId.set(source.id);
    this.sourceFormError.set(null);
    this.notice.set(null);
    const sourceType: AcquisitionSourceType =
      source.sourceType === 'Sitemap' || source.sourceType === 'GitHubDataset' ? source.sourceType : 'Rss';
    this.sourceForm.reset({
      name: source.name,
      sourceType,
      baseUrl: source.baseUrl,
      isActive: source.isActive,
      isScheduled: source.isScheduled,
      scheduleIntervalMinutes: source.scheduleIntervalMinutes,
      adapterKey: source.adapterKey ?? '',
      configurationJson: source.configurationJson ?? '',
    });
    this.sourceFormVisible.set(true);
  }

  cancelSourceForm(): void {
    this.sourceFormVisible.set(false);
    this.editingSourceId.set(null);
    this.sourceFormError.set(null);
  }

  saveSource(): void {
    this.sourceFormError.set(null);
    if (this.sourceForm.invalid || this.savingSource()) {
      this.sourceForm.markAllAsTouched();
      return;
    }

    const raw = this.sourceForm.getRawValue();
    if (raw.isScheduled && (!raw.scheduleIntervalMinutes || raw.scheduleIntervalMinutes <= 0)) {
      this.sourceForm.controls.scheduleIntervalMinutes.markAsTouched();
      this.sourceFormError.set('A positive schedule interval in minutes is required when scheduling is enabled.');
      return;
    }

    const configText = raw.configurationJson?.trim() || null;
    if (raw.sourceType === 'GitHubDataset') {
      if (!configText) {
        this.sourceForm.controls.configurationJson.markAsTouched();
        this.sourceFormError.set('Configuration JSON is required for GitHubDataset sources.');
        return;
      }
      try {
        JSON.parse(configText);
      } catch {
        this.sourceForm.controls.configurationJson.markAsTouched();
        this.sourceFormError.set('Configuration JSON must be valid JSON.');
        return;
      }
    }

    const request: AdminAcquisitionSourceRequest = {
      name: raw.name?.trim() ?? '',
      sourceType: raw.sourceType ?? 'Rss',
      baseUrl: raw.baseUrl?.trim() ?? '',
      isActive: Boolean(raw.isActive),
      isScheduled: Boolean(raw.isScheduled),
      scheduleIntervalMinutes: raw.isScheduled ? (raw.scheduleIntervalMinutes ?? null) : null,
      adapterKey: raw.adapterKey?.trim() || null,
      configurationJson: configText,
    };

    this.savingSource.set(true);
    const id = this.editingSourceId();
    const op = id === null ? this.api.createSource(request) : this.api.updateSource(id, request);
    op.subscribe({
      next: () => {
        this.savingSource.set(false);
        this.sourceFormVisible.set(false);
        this.editingSourceId.set(null);
        this.notice.set(id === null ? 'Acquisition source created.' : 'Acquisition source updated.');
        this.loadSources();
      },
      error: (err: unknown) => {
        this.savingSource.set(false);
        this.sourceFormError.set(extractAdminApiError(err, 'Source could not be saved.'));
      },
    });
  }

  hasInvalidConfigurationJson(): boolean {
    const raw = this.sourceForm.getRawValue();
    if (raw.sourceType !== 'GitHubDataset') {
      return false;
    }
    const configText = raw.configurationJson?.trim();
    if (!configText) {
      return false;
    }
    try {
      JSON.parse(configText);
      return false;
    } catch {
      return true;
    }
  }

  runSource(source: AdminAcquisitionSource): void {
    if (!source.isActive || this.runningSourceId() !== null) return;
    this.runningSourceId.set(source.id);
    this.sourcesError.set(null);
    this.notice.set(null);
    this.api.runSource(source.id).subscribe({
      next: (job) => {
        this.runningSourceId.set(null);
        this.notice.set(`Acquisition job queued for "${source.name}" (${job.id}).`);
        this.loadJobs();
      },
      error: (err: unknown) => {
        this.runningSourceId.set(null);
        this.sourcesError.set(extractAdminApiError(err, 'Could not start acquisition run.'));
      },
    });
  }

  submitBulkUrls(): void {
    if (this.bulkSubmitting()) return;
    this.bulkError.set(null);
    this.notice.set(null);

    const urls = this.bulkUrlsText()
      .split(/\r?\n/)
      .map((line) => line.trim())
      .filter((line) => line.length > 0);

    if (urls.length === 0) {
      this.bulkError.set('Enter at least one HTTP or HTTPS URL.');
      return;
    }

    if (urls.length > this.maxBulkUrls) {
      this.bulkError.set(`A maximum of ${this.maxBulkUrls} URLs can be submitted per batch (currently ${urls.length}).`);
      return;
    }

    const invalidUrl = urls.find((url) => !/^https?:\/\/[^\s]+$/i.test(url));
    if (invalidUrl) {
      this.bulkError.set(`Invalid URL format: ${invalidUrl}`);
      return;
    }

    this.bulkSubmitting.set(true);
    this.api.submitBulkUrls({ urls }).subscribe({
      next: (job) => {
        this.bulkSubmitting.set(false);
        this.bulkUrlsText.set('');
        this.notice.set(`Bulk URL job queued (${urls.length} URL${urls.length === 1 ? '' : 's'}, job ${job.id}).`);
        this.jobPage.set(1);
        this.loadJobs();
      },
      error: (err: unknown) => {
        this.bulkSubmitting.set(false);
        this.bulkError.set(extractAdminApiError(err, 'Bulk URLs could not be submitted.'));
      },
    });
  }

  loadJobs(): void {
    this.jobsLoading.set(true);
    this.jobsError.set(null);
    this.api
      .getJobs({
        page: this.jobPage(),
        pageSize: this.jobPageSize,
        status: this.jobStatusFilter(),
        jobType: this.jobTypeFilter(),
        sourceId: this.jobSourceFilter(),
      })
      .subscribe({
        next: (result) => {
          this.jobs.set(result.items);
          this.jobTotalCount.set(result.totalCount);
          this.jobTotalPages.set(result.totalPages);
          this.jobsLoading.set(false);
        },
        error: (err: unknown) => {
          this.jobsError.set(extractAdminApiError(err, 'Acquisition jobs could not be loaded.'));
          this.jobsLoading.set(false);
        },
      });
  }

  updateJobFilter(filter: 'jobStatusFilter' | 'jobTypeFilter', value: string): void {
    this[filter].set(value);
    this.jobPage.set(1);
    this.loadJobs();
  }

  updateJobSourceFilter(value: string): void {
    const parsed = value ? Number(value) : null;
    this.jobSourceFilter.set(parsed && Number.isFinite(parsed) ? parsed : null);
    this.jobPage.set(1);
    this.loadJobs();
  }

  changeJobPage(delta: number): void {
    const next = this.jobPage() + delta;
    if (next < 1 || next > this.jobTotalPages()) return;
    this.jobPage.set(next);
    this.loadJobs();
  }

  viewJob(job: AdminAcquisitionJob): void {
    this.jobDetailLoading.set(true);
    this.jobDetailError.set(null);
    this.api.getJob(job.id).subscribe({
      next: (detail) => {
        this.selectedJobDetail.set(detail);
        this.jobDetailLoading.set(false);
      },
      error: (err: unknown) => {
        this.jobDetailError.set(extractAdminApiError(err, 'Job details could not be loaded.'));
        this.jobDetailLoading.set(false);
      },
    });
  }

  closeJobDetail(): void {
    this.selectedJobDetail.set(null);
    this.jobDetailError.set(null);
  }

  canCancel(job: AdminAcquisitionJob): boolean {
    return (job.status === 'Pending' || job.status === 'Processing') && !job.cancellationRequested;
  }

  cancelJob(job: AdminAcquisitionJob): void {
    if (!this.canCancel(job) || this.cancellingJobId() !== null) return;
    this.cancellingJobId.set(job.id);
    this.jobsError.set(null);
    this.notice.set(null);
    this.api.cancelJob(job.id).subscribe({
      next: (updated) => {
        this.cancellingJobId.set(null);
        this.notice.set(
          updated.status === 'Cancelled'
            ? `Job ${updated.id} cancelled.`
            : `Cancellation requested for job ${updated.id}.`
        );
        this.loadJobs();
        if (this.selectedJobDetail()?.job.id === job.id) {
          this.viewJob(updated);
        }
      },
      error: (err: unknown) => {
        this.cancellingJobId.set(null);
        this.jobsError.set(extractAdminApiError(err, 'Job could not be cancelled.'));
      },
    });
  }
}
