import { Component, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { EMPTY, Subject } from 'rxjs';
import { catchError, debounceTime, distinctUntilChanged, switchMap } from 'rxjs/operators';
import { AdminNav } from '../../layout/admin-nav/admin-nav';
import { AdminCategoryService } from '../../services/admin-category.service';
import { extractAdminApiError } from '../../services/admin-error';
import type { AdminCategory, AdminCategoryRequest } from '../../models/admin-category';

@Component({
  selector: 'app-admin-categories',
  imports: [AdminNav, ReactiveFormsModule],
  templateUrl: './admin-categories.html',
  styleUrl: './admin-categories.scss',
})
export class AdminCategories {
  private readonly fb = inject(FormBuilder);
  private readonly api = inject(AdminCategoryService);
  readonly categories = signal<AdminCategory[]>([]);
  readonly loading = signal(false);
  readonly saving = signal(false);
  readonly error = signal<string | null>(null);
  readonly notice = signal<string | null>(null);
  readonly search = signal('');
  readonly editingId = signal<number | null>(null);
  readonly formVisible = signal(false);
  readonly form = this.fb.group({
    name: ['', [Validators.required, Validators.pattern(/\S/), Validators.maxLength(120)]],
    description: ['', Validators.maxLength(2000)],
  });

  private readonly searchInput$ = new Subject<string>();
  private readonly loadRequests$ = new Subject<void>();

  constructor() {
    this.searchInput$
      .pipe(debounceTime(300), distinctUntilChanged(), takeUntilDestroyed())
      .subscribe((value) => {
        this.search.set(value);
        this.load();
      });

    this.loadRequests$
      .pipe(
        switchMap(() => {
          this.loading.set(true);
          this.error.set(null);
          return this.api.list(this.search()).pipe(
            catchError((err: unknown) => {
              this.error.set(extractAdminApiError(err, 'Categories could not be loaded.'));
              this.loading.set(false);
              return EMPTY;
            })
          );
        }),
        takeUntilDestroyed()
      )
      .subscribe((categories) => {
        this.categories.set(categories);
        this.loading.set(false);
      });

    this.load();
  }

  load(): void {
    this.loadRequests$.next();
  }

  searchFor(value: string): void {
    this.search.set(value);
    this.searchInput$.next(value);
  }

  startCreate(): void {
    this.editingId.set(null);
    this.form.reset({ name: '', description: '' });
    this.form.enable();
    this.notice.set(null);
    this.error.set(null);
    this.formVisible.set(true);
  }

  edit(category: AdminCategory): void {
    this.editingId.set(category.id);
    this.formVisible.set(true);
    this.notice.set(null);
    this.error.set(null);
    this.form.disable();
    this.api.get(category.id).subscribe({
      next: (value) => { this.form.patchValue({ name: value.name, description: value.description ?? '' }); this.form.enable(); },
      error: (err: unknown) => { this.error.set(extractAdminApiError(err, 'This category could not be loaded for editing.')); this.form.enable(); },
    });
  }

  cancel(): void { this.formVisible.set(false); this.editingId.set(null); this.form.enable(); }

  submit(): void {
    if (this.saving()) return;
    if (this.form.invalid) { this.form.markAllAsTouched(); return; }
    const value = this.form.getRawValue();
    const request: AdminCategoryRequest = {
      name: value.name?.trim() ?? '',
      description: value.description?.trim() || null,
    };
    this.saving.set(true);
    this.error.set(null);
    this.notice.set(null);
    const id = this.editingId();
    const save = id === null ? this.api.create(request) : this.api.update(id, request);
    save.subscribe({
      next: () => {
        this.saving.set(false);
        this.formVisible.set(false);
        this.editingId.set(null);
        this.notice.set(id === null ? 'Category created.' : 'Category updated. Existing tool links were preserved.');
        this.load();
      },
      error: (response: unknown) => {
        this.saving.set(false);
        this.error.set(extractAdminApiError(response, 'Category could not be saved.'));
      },
    });
  }
}
