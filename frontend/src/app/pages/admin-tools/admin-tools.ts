import { Component, inject, signal } from '@angular/core';
import { FormBuilder, FormsModule, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AdminNav } from '../../layout/admin-nav/admin-nav';
import { AdminAcquisitionService } from '../../services/admin-acquisition.service';
import { CategoryService } from '../../services/category.service';
import { AdminAiToolService } from '../../services/admin-ai-tool.service';
import { extractAdminApiError } from '../../services/admin-error';
import type { AdminAcquisitionSource } from '../../models/admin-acquisition';
import type { Category } from '../../models/category';
import type { AdminAiTool, AdminAiToolRequest, AdminToolQuery } from '../../models/admin-ai-tool';

@Component({
  selector: 'app-admin-tools',
  imports: [AdminNav, FormsModule, ReactiveFormsModule, RouterLink],
  templateUrl: './admin-tools.html',
  styleUrl: './admin-tools.scss',
})
export class AdminTools {
  private readonly fb = inject(FormBuilder);
  private readonly toolsApi = inject(AdminAiToolService);
  private readonly acquisitionApi = inject(AdminAcquisitionService);
  private readonly categoriesApi = inject(CategoryService);
  readonly tools = signal<AdminAiTool[]>([]);
  readonly categories = signal<Category[]>([]);
  readonly sources = signal<AdminAcquisitionSource[]>([]);
  readonly loading = signal(false);
  readonly categoriesLoading = signal(true);
  readonly saving = signal(false);
  readonly error = signal<string | null>(null);
  readonly categoryError = signal(false);
  readonly notice = signal<string | null>(null);
  readonly editingId = signal<number | null>(null);
  readonly formVisible = signal(false);
  readonly page = signal(1);
  readonly pageSize = 20;
  readonly totalPages = signal(0);
  readonly totalCount = signal(0);
  readonly search = signal('');
  readonly verificationStatus = signal('');
  readonly approvalStatus = signal('');
  readonly isPublished = signal('');
  readonly acquisitionMethod = signal('');
  readonly sourceId = signal<number | null>(null);
  readonly verificationStatuses = ['Pending', 'Verified', 'Rejected'];
  readonly approvalStatuses = ['Pending', 'Approved', 'Rejected'];
  readonly acquisitionMethods = ['Manual', 'AutomatedDiscovery', 'ExternalApi'];

  readonly form = this.fb.group({
    name: ['', [Validators.required, Validators.pattern(/\S/), Validators.maxLength(200)]],
    shortDescription: ['', [Validators.required, Validators.pattern(/\S/), Validators.maxLength(500)]],
    description: ['', Validators.maxLength(4000)],
    officialUrl: ['', [Validators.required, Validators.maxLength(2048), Validators.pattern(/^https?:\/\/[^\s]+$/i)]],
    logoUrl: ['', [Validators.maxLength(2048), Validators.pattern(/^$|^https?:\/\/[^\s]+$/i)]],
    categoryId: [null as number | null],
  });

  constructor() {
    this.loadCategories();
    this.loadSources();
    this.load();
  }

  loadSources(): void {
    this.acquisitionApi.getSources().subscribe({
      next: (sources) => this.sources.set(sources),
      error: () => this.sources.set([]),
    });
  }

  loadCategories(): void {
    this.categoriesLoading.set(true);
    this.categoryError.set(false);
    this.categoriesApi.getCategories().subscribe({
      next: (categories) => { this.categories.set(categories); this.categoriesLoading.set(false); },
      error: () => { this.categoryError.set(true); this.categoriesLoading.set(false); },
    });
  }

  load(): void {
    this.loading.set(true);
    this.error.set(null);
    this.toolsApi.list(this.query()).subscribe({
      next: (result) => {
        this.tools.set(result.items);
        this.totalCount.set(result.totalCount);
        this.totalPages.set(result.totalPages);
        this.loading.set(false);
      },
      error: (err: unknown) => { this.error.set(extractAdminApiError(err, 'AI tools could not be loaded.')); this.loading.set(false); },
    });
  }

  updateFilter(
    filter: 'search' | 'verificationStatus' | 'approvalStatus' | 'isPublished' | 'acquisitionMethod',
    value: string
  ): void {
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

  changePage(delta: number): void {
    const next = this.page() + delta;
    if (next < 1 || next > this.totalPages()) return;
    this.page.set(next);
    this.load();
  }

  startCreate(): void {
    this.editingId.set(null);
    this.form.reset({ name: '', shortDescription: '', description: '', officialUrl: '', logoUrl: '', categoryId: null });
    this.notice.set(null);
    this.error.set(null);
    this.formVisible.set(true);
  }

  edit(tool: AdminAiTool): void {
    this.notice.set(null);
    this.error.set(null);
    this.editingId.set(tool.id);
    this.formVisible.set(true);
    this.form.disable();
    this.toolsApi.get(tool.id).subscribe({
      next: (value) => {
        this.form.patchValue({
          name: value.name, shortDescription: value.shortDescription,
          description: value.description ?? '', officialUrl: value.officialUrl,
          logoUrl: value.logoUrl ?? '', categoryId: value.category?.id ?? null,
        });
        this.form.enable();
      },
      error: () => { this.error.set('This AI tool could not be loaded for editing.'); this.form.enable(); },
    });
  }

  cancelForm(): void {
    this.formVisible.set(false);
    this.editingId.set(null);
    this.form.enable();
  }

  submit(): void {
    if (this.form.invalid || this.saving()) {
      this.form.markAllAsTouched();
      return;
    }
    const value = this.form.getRawValue();
    const request: AdminAiToolRequest = {
      name: value.name?.trim() ?? '', shortDescription: value.shortDescription?.trim() ?? '',
      description: value.description?.trim() || null, officialUrl: value.officialUrl?.trim() ?? '',
      logoUrl: value.logoUrl?.trim() || null, categoryId: value.categoryId,
    };
    this.saving.set(true);
    this.error.set(null);
    this.notice.set(null);
    const editingId = this.editingId();
    const save = editingId === null ? this.toolsApi.create(request) : this.toolsApi.update(editingId, request);
    save.subscribe({
      next: () => {
        this.saving.set(false);
        this.notice.set(editingId === null ? 'AI tool created. It remains pending and unpublished.' : 'AI tool changes saved. Lifecycle status was preserved.');
        this.formVisible.set(false);
        this.editingId.set(null);
        this.load();
      },
      error: (response: unknown) => {
        this.saving.set(false);
        this.error.set(extractAdminApiError(response, 'Changes could not be saved. Check the fields and try again.'));
      },
    });
  }

  private query(): AdminToolQuery {
    return {
      page: this.page(), pageSize: this.pageSize, search: this.search(),
      verificationStatus: this.verificationStatus(), approvalStatus: this.approvalStatus(),
      isPublished: this.isPublished(), acquisitionMethod: this.acquisitionMethod(),
      sourceId: this.sourceId(),
    };
  }
}
