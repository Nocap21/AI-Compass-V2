import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { EMPTY, Subject } from 'rxjs';
import { catchError, debounceTime, distinctUntilChanged, switchMap } from 'rxjs/operators';
import { AdminNav } from '../../layout/admin-nav/admin-nav';
import type { AdminAcquisitionSource } from '../../models/admin-acquisition';
import type {
  AdminAiTool,
  AdminAiToolDetail,
  AdminAiToolRequest,
  AdminToolQuery,
} from '../../models/admin-ai-tool';
import type { Category } from '../../models/category';
import { AdminAcquisitionService } from '../../services/admin-acquisition.service';
import { AdminAiToolService } from '../../services/admin-ai-tool.service';
import { extractAdminApiError } from '../../services/admin-error';
import { CategoryService } from '../../services/category.service';

type ReviewQueue = 'verification' | 'approval';
type ReviewAction = 'verify' | 'rejectVerification' | 'reopenVerification' | 'approve' | 'rejectApproval' | 'reopenApproval';

@Component({
  selector: 'app-admin-review',
  imports: [AdminNav, DatePipe, ReactiveFormsModule],
  templateUrl: './admin-review.html',
  styleUrl: './admin-review.scss',
})
export class AdminReview {
  private readonly fb = inject(FormBuilder);
  private readonly route = inject(ActivatedRoute);
  private readonly api = inject(AdminAiToolService);
  private readonly acquisitionApi = inject(AdminAcquisitionService);
  private readonly categoriesApi = inject(CategoryService);

  readonly queue = signal<ReviewQueue>('verification');
  readonly tools = signal<AdminAiTool[]>([]);
  readonly sources = signal<AdminAcquisitionSource[]>([]);
  readonly categories = signal<Category[]>([]);

  readonly loading = signal(false);
  readonly busyToolId = signal<number | null>(null);
  readonly error = signal<string | null>(null);
  readonly notice = signal<string | null>(null);

  readonly page = signal(1);
  readonly pageSize = 20;
  readonly totalCount = signal(0);
  readonly totalPages = signal(0);

  readonly search = signal('');
  readonly verificationStatus = signal('Pending');
  readonly approvalStatus = signal('');
  readonly isPublished = signal('');
  readonly acquisitionMethod = signal('');
  readonly sourceId = signal<number | null>(null);
  readonly sortBy = signal<'createdAt' | 'name'>('createdAt');
  readonly sortDirection = signal<'desc' | 'asc'>('desc');

  readonly selectedDetail = signal<AdminAiToolDetail | null>(null);
  readonly detailLoading = signal(false);
  readonly detailError = signal<string | null>(null);
  readonly editingDetail = signal(false);
  readonly savingEdit = signal(false);
  readonly editError = signal<string | null>(null);

  readonly verificationStatuses = ['Pending', 'Verified', 'Rejected'];
  readonly approvalStatuses = ['Pending', 'Approved', 'Rejected'];
  readonly acquisitionMethods = ['Manual', 'AutomatedDiscovery', 'ExternalApi'];

  readonly editForm = this.fb.group({
    name: ['', [Validators.required, Validators.pattern(/\S/), Validators.maxLength(200)]],
    shortDescription: ['', [Validators.required, Validators.pattern(/\S/), Validators.maxLength(500)]],
    description: ['', Validators.maxLength(4000)],
    officialUrl: ['', [Validators.required, Validators.maxLength(2048), Validators.pattern(/^https?:\/\/[^\s]+$/i)]],
    logoUrl: ['', [Validators.maxLength(2048), Validators.pattern(/^$|^https?:\/\/[^\s]+$/i)]],
    categoryId: [null as number | null],
  });

  private readonly searchInput$ = new Subject<string>();
  private readonly loadRequests$ = new Subject<void>();

  constructor() {
    this.searchInput$
      .pipe(debounceTime(300), distinctUntilChanged(), takeUntilDestroyed())
      .subscribe((value) => {
        this.search.set(value);
        this.page.set(1);
        this.load();
      });

    this.loadRequests$
      .pipe(
        switchMap(() => {
          this.loading.set(true);
          this.error.set(null);
          return this.api.list(this.buildQuery()).pipe(
            catchError((err: unknown) => {
              this.error.set(extractAdminApiError(err, 'The review queue could not be loaded.'));
              this.loading.set(false);
              return EMPTY;
            })
          );
        }),
        takeUntilDestroyed()
      )
      .subscribe((result) => {
        this.tools.set(result.items);
        this.totalCount.set(result.totalCount);
        this.totalPages.set(result.totalPages);
        this.loading.set(false);
      });

    this.loadFilterLookups();
    const initialToolId = Number(this.route.snapshot.queryParamMap.get('toolId'));
    if (Number.isInteger(initialToolId) && initialToolId > 0) {
      this.inspectTool(initialToolId);
    }
    this.load();
  }

  selectQueue(queue: ReviewQueue): void {
    if (this.queue() === queue) return;
    this.queue.set(queue);
    if (queue === 'verification') {
      this.verificationStatus.set('Pending');
      this.approvalStatus.set('');
    } else {
      this.verificationStatus.set('Verified');
      this.approvalStatus.set('Pending');
    }
    this.page.set(1);
    this.load();
  }

  load(): void {
    this.loadRequests$.next();
  }

  updateTextFilter(
    filter: 'search' | 'verificationStatus' | 'approvalStatus' | 'isPublished' | 'acquisitionMethod',
    value: string
  ): void {
    if (filter === 'search') {
      this.search.set(value);
      this.searchInput$.next(value);
      return;
    }
    this[filter].set(value);
    this.page.set(1);
    this.load();
  }

  updateSourceFilter(value: string): void {
    const parsed = value ? Number(value) : null;
    this.sourceId.set(parsed && Number.isFinite(parsed) ? parsed : null);
    this.page.set(1);
    this.load();
  }

  updateSort(sortBy: string, sortDirection: string): void {
    this.sortBy.set(sortBy === 'name' ? 'name' : 'createdAt');
    this.sortDirection.set(sortDirection === 'asc' ? 'asc' : 'desc');
    this.page.set(1);
    this.load();
  }

  changePage(delta: number): void {
    const next = this.page() + delta;
    if (next < 1 || next > this.totalPages()) return;
    this.page.set(next);
    this.load();
  }

  inspectTool(id: number): void {
    this.detailLoading.set(true);
    this.detailError.set(null);
    this.editingDetail.set(false);
    this.editError.set(null);
    this.api.get(id).subscribe({
      next: (detail) => {
        this.selectedDetail.set(detail);
        this.detailLoading.set(false);
      },
      error: (err: unknown) => {
        this.detailError.set(extractAdminApiError(err, 'Candidate details could not be loaded.'));
        this.detailLoading.set(false);
      },
    });
  }

  closeDetail(): void {
    this.selectedDetail.set(null);
    this.detailError.set(null);
    this.editingDetail.set(false);
    this.editError.set(null);
  }

  startEdit(detail: AdminAiToolDetail): void {
    this.editError.set(null);
    this.editForm.reset({
      name: detail.name,
      shortDescription: detail.shortDescription,
      description: detail.description ?? '',
      officialUrl: detail.officialUrl,
      logoUrl: detail.logoUrl ?? '',
      categoryId: detail.category?.id ?? null,
    });
    this.editingDetail.set(true);
  }

  cancelEdit(): void {
    this.editingDetail.set(false);
    this.editError.set(null);
  }

  saveEdit(): void {
    const current = this.selectedDetail();
    if (!current || this.editForm.invalid || this.savingEdit()) {
      this.editForm.markAllAsTouched();
      return;
    }

    const raw = this.editForm.getRawValue();
    const request: AdminAiToolRequest = {
      name: raw.name?.trim() ?? '',
      shortDescription: raw.shortDescription?.trim() ?? '',
      description: raw.description?.trim() || null,
      officialUrl: raw.officialUrl?.trim() ?? '',
      logoUrl: raw.logoUrl?.trim() || null,
      categoryId: raw.categoryId,
    };

    this.savingEdit.set(true);
    this.editError.set(null);
    this.api.update(current.id, request).subscribe({
      next: () => {
        this.savingEdit.set(false);
        this.editingDetail.set(false);
        this.notice.set('Candidate metadata saved. Lifecycle status was preserved.');
        this.inspectTool(current.id);
        this.load();
      },
      error: (response: unknown) => {
        this.savingEdit.set(false);
        this.editError.set(extractAdminApiError(response, 'Metadata could not be saved.'));
      },
    });
  }

  runAction(tool: AdminAiTool, action: ReviewAction): void {
    if (this.busyToolId() !== null) return;
    this.busyToolId.set(tool.id);
    this.error.set(null);
    this.notice.set(null);
    this.api[action](tool.id).subscribe({
      next: () => {
        this.busyToolId.set(null);
        this.notice.set(this.actionMessage(action));
        if (this.selectedDetail()?.id === tool.id) {
          this.inspectTool(tool.id);
        }
        this.load();
      },
      error: (response: unknown) => {
        this.busyToolId.set(null);
        this.error.set(extractAdminApiError(response, 'The review action could not be completed.'));
      },
    });
  }

  private loadFilterLookups(): void {
    this.acquisitionApi.getSources().subscribe({
      next: (sources) => this.sources.set(sources),
      error: () => this.sources.set([]),
    });
    this.categoriesApi.getCategories().subscribe({
      next: (categories) => this.categories.set(categories),
      error: () => this.categories.set([]),
    });
  }

  private buildQuery(): AdminToolQuery {
    return {
      page: this.page(),
      pageSize: this.pageSize,
      search: this.search(),
      verificationStatus: this.verificationStatus(),
      approvalStatus: this.approvalStatus(),
      isPublished: this.isPublished(),
      acquisitionMethod: this.acquisitionMethod(),
      sourceId: this.sourceId(),
      sortBy: this.sortBy(),
      sortDirection: this.sortDirection(),
    };
  }

  private actionMessage(action: ReviewAction): string {
    return ({
      verify: 'Tool verified.',
      rejectVerification: 'Verification rejected; approval reset and publication cleared.',
      reopenVerification: 'Verification reopened.',
      approve: 'Tool approved; it remains unpublished.',
      rejectApproval: 'Approval rejected.',
      reopenApproval: 'Approval reopened.',
    } satisfies Record<ReviewAction, string>)[action];
  }
}
