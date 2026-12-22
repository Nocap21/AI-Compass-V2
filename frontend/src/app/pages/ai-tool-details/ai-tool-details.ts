import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectorRef, Component, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { catchError, distinctUntilChanged, filter, map, merge, of, Subject, switchMap } from 'rxjs';
import { AuthService } from '../../auth/auth.service';
import type { ToolDetail } from '../../models/tool-detail';
import { AiToolService } from '../../services/ai-tool.service';
import { CollectionService } from '../../services/collection.service';
import { RecommendationService } from '../../services/recommendation.service';
import { ToolComparisonService } from '../../services/tool-comparison.service';
import { ToolBookmarkService } from '../../services/tool-bookmark.service';

type DetailRequestResult = { tool: ToolDetail } | { error: unknown };

@Component({
  imports: [ReactiveFormsModule, RouterLink],
  selector: 'app-ai-tool-details',
  styleUrl: './ai-tool-details.scss',
  templateUrl: './ai-tool-details.html',
})
export class AiToolDetails implements OnInit {
  readonly auth = inject(AuthService);
  readonly comparison = inject(ToolComparisonService);
  readonly bookmarks = inject(ToolBookmarkService);
  readonly collectionService = inject(CollectionService);
  private readonly recommendationService = inject(RecommendationService);
  private readonly formBuilder = inject(NonNullableFormBuilder);
  private readonly route = inject(ActivatedRoute);
  private readonly aiToolService = inject(AiToolService);
  private readonly changeDetector = inject(ChangeDetectorRef);
  private readonly destroyRef = inject(DestroyRef);
  private readonly retry$ = new Subject<void>();

  readonly pendingCollectionId = signal<number | null>(null);
  readonly collectionError = signal<string | null>(null);
  readonly creatingCollection = signal(false);
  readonly newCollectionForm = this.formBuilder.group({
    name: ['', [Validators.required, Validators.maxLength(120)]],
  });

  slug = '';
  tool: ToolDetail | null = null;
  loading = true;
  error = false;
  notFound = false;

  ngOnInit(): void {
    this.route.paramMap
      .pipe(
        map((params) => params.get('slug')),
        filter((slug): slug is string => slug !== null),
        distinctUntilChanged(),
        switchMap((slug) => {
          this.slug = slug;
          return merge(of(undefined), this.retry$).pipe(
            switchMap(() => {
              this.loading = true;
              this.error = false;
              this.notFound = false;
              this.tool = null;
              this.changeDetector.markForCheck();
              return this.aiToolService.getToolBySlug(slug).pipe(
                map((tool) => ({ tool }) as DetailRequestResult),
                catchError((error: unknown) => of({ error } as DetailRequestResult)),
              );
            }),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((result) => {
        this.loading = false;
        if ('tool' in result) {
          this.tool = result.tool;
          this.error = false;
          this.notFound = false;
          this.recommendationService.recordToolView(result.tool.slug);
        } else if (result.error instanceof HttpErrorResponse && result.error.status === 404) {
          this.tool = null;
          this.error = false;
          this.notFound = true;
        } else {
          this.tool = null;
          this.error = true;
          this.notFound = false;
        }
        this.changeDetector.markForCheck();
      });
  }

  retry(): void {
    this.retry$.next();
  }

  toggleComparison(slug: string, name?: string): void {
    if (this.comparison.isSelected(slug)) this.comparison.remove(slug);
    else this.comparison.add(slug, name);
  }

  toggleBookmark(slug: string): void {
    this.bookmarks.toggle(slug);
  }

  async toggleCollectionMembership(collectionId: number, slug: string): Promise<void> {
    this.pendingCollectionId.set(collectionId);
    this.collectionError.set(null);
    try {
      if (this.collectionService.containsTool(collectionId, slug)) {
        await this.collectionService.removeTool(collectionId, slug);
      } else {
        await this.collectionService.addTool(collectionId, slug);
      }
    } catch {
      this.collectionError.set('Could not update collection membership. Please try again.');
    } finally {
      this.pendingCollectionId.set(null);
    }
  }

  async createAndAddToCollection(slug: string): Promise<void> {
    this.collectionError.set(null);
    const name = this.newCollectionForm.controls.name.value.trim();
    if (!name || this.newCollectionForm.invalid) {
      this.newCollectionForm.markAllAsTouched();
      return;
    }

    this.creatingCollection.set(true);
    try {
      const created = await this.collectionService.createCollection({ name, description: null });
      await this.collectionService.addTool(created.id, slug);
      this.newCollectionForm.reset();
    } catch {
      this.collectionError.set('Could not create collection and add tool. Please try again.');
    } finally {
      this.creatingCollection.set(false);
    }
  }
}
