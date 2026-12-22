import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectorRef, Component, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { catchError, distinctUntilChanged, filter, map, merge, of, Subject, switchMap } from 'rxjs';
import type { CollectionDetail } from '../../models/collection';
import { CollectionService } from '../../services/collection.service';

type CollectionLoadResult = { collection: CollectionDetail } | { error: unknown };

@Component({
  imports: [ReactiveFormsModule, RouterLink],
  selector: 'app-collection-details',
  styleUrl: './collection-details.scss',
  templateUrl: './collection-details.html',
})
export class CollectionDetails implements OnInit {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly collectionService = inject(CollectionService);
  private readonly formBuilder = inject(NonNullableFormBuilder);
  private readonly changeDetector = inject(ChangeDetectorRef);
  private readonly destroyRef = inject(DestroyRef);
  private readonly reload$ = new Subject<void>();

  collection: CollectionDetail | null = null;
  loading = true;
  error = false;
  notFound = false;

  readonly editing = signal(false);
  readonly saving = signal(false);
  readonly editError = signal<string | null>(null);
  readonly confirmingDelete = signal(false);
  readonly deleting = signal(false);
  readonly actionError = signal<string | null>(null);
  readonly removingSlug = signal<string | null>(null);

  readonly editForm = this.formBuilder.group({
    name: ['', [Validators.required, Validators.maxLength(120)]],
    description: ['', [Validators.maxLength(1000)]],
  });

  ngOnInit(): void {
    this.route.paramMap
      .pipe(
        map((params) => Number(params.get('id'))),
        filter((id) => Number.isInteger(id) && id > 0),
        distinctUntilChanged(),
        switchMap((id) =>
          merge(of(undefined), this.reload$).pipe(
            switchMap(() => {
              this.loading = true;
              this.error = false;
              this.notFound = false;
              this.collection = null;
              this.changeDetector.markForCheck();
              return this.collectionService.getCollection(id).pipe(
                map((collection) => ({ collection }) as CollectionLoadResult),
                catchError((err: unknown) => of({ error: err } as CollectionLoadResult)),
              );
            }),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((result) => {
        this.loading = false;
        if ('collection' in result) {
          this.collection = result.collection;
          this.error = false;
          this.notFound = false;
        } else if (result.error instanceof HttpErrorResponse && result.error.status === 404) {
          this.collection = null;
          this.error = false;
          this.notFound = true;
        } else {
          this.collection = null;
          this.error = true;
          this.notFound = false;
        }
        this.changeDetector.markForCheck();
      });
  }

  retry(): void {
    this.reload$.next();
  }

  startEdit(): void {
    if (!this.collection) return;
    this.editing.set(true);
    this.editError.set(null);
    this.confirmingDelete.set(false);
    this.editForm.setValue({
      name: this.collection.name,
      description: this.collection.description ?? '',
    });
  }

  cancelEdit(): void {
    this.editing.set(false);
    this.editError.set(null);
  }

  async submitEdit(): Promise<void> {
    if (!this.collection) return;
    this.editError.set(null);
    const trimmedName = this.editForm.controls.name.value.trim();
    if (!trimmedName || this.editForm.invalid) {
      this.editForm.markAllAsTouched();
      if (!trimmedName) this.editError.set('Collection name is required.');
      return;
    }

    this.saving.set(true);
    try {
      const description = this.editForm.controls.description.value.trim() || null;
      this.collection = await this.collectionService.updateCollection(this.collection.id, {
        name: trimmedName,
        description,
      });
      this.editing.set(false);
      this.changeDetector.markForCheck();
    } catch {
      this.editError.set('Could not update collection. Please try again.');
    } finally {
      this.saving.set(false);
    }
  }

  requestDelete(): void {
    this.confirmingDelete.set(true);
    this.editing.set(false);
    this.actionError.set(null);
  }

  cancelDelete(): void {
    this.confirmingDelete.set(false);
  }

  async confirmDelete(): Promise<void> {
    if (!this.collection) return;
    this.deleting.set(true);
    this.actionError.set(null);
    try {
      await this.collectionService.deleteCollection(this.collection.id);
      await this.router.navigateByUrl('/collections');
    } catch {
      this.actionError.set('Could not delete this collection. Please try again.');
      this.deleting.set(false);
    }
  }

  async removeTool(slug: string): Promise<void> {
    if (!this.collection) return;
    this.removingSlug.set(slug);
    this.actionError.set(null);
    try {
      await this.collectionService.removeTool(this.collection.id, slug);
      const remaining = this.collection.items.filter((item) => item.slug !== slug);
      this.collection = {
        ...this.collection,
        items: remaining,
        itemCount: remaining.length,
      };
      this.changeDetector.markForCheck();
    } catch {
      this.actionError.set('Could not remove tool from collection. Please try again.');
    } finally {
      this.removingSlug.set(null);
    }
  }
}
