import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectorRef, Component, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { catchError, distinctUntilChanged, filter, map, merge, of, Subject, switchMap } from 'rxjs';
import type { ToolDetail } from '../../models/tool-detail';
import { AiToolService } from '../../services/ai-tool.service';
import { RecommendationService } from '../../services/recommendation.service';
import { ToolComparisonService } from '../../services/tool-comparison.service';
import { ToolBookmarkService } from '../../services/tool-bookmark.service';

type DetailRequestResult = { tool: ToolDetail } | { error: unknown };

@Component({
  imports: [RouterLink],
  selector: 'app-ai-tool-details',
  styleUrl: './ai-tool-details.scss',
  templateUrl: './ai-tool-details.html',
})
export class AiToolDetails implements OnInit {
  readonly comparison = inject(ToolComparisonService);
  readonly bookmarks = inject(ToolBookmarkService);
  private readonly recommendationService = inject(RecommendationService);
  private readonly route = inject(ActivatedRoute);
  private readonly aiToolService = inject(AiToolService);
  private readonly changeDetector = inject(ChangeDetectorRef);
  private readonly destroyRef = inject(DestroyRef);
  private readonly retry$ = new Subject<void>();

  slug = '';
  tool: ToolDetail | null = null;
  loading = true;
  error = false;
  notFound = false;
  readonly failedLogoIds = signal<ReadonlySet<number>>(new Set());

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

  hasLogo(tool: ToolDetail): boolean {
    return Boolean(tool.logoUrl?.trim()) && !this.failedLogoIds().has(tool.id);
  }

  markLogoFailed(toolId: number): void {
    if (this.failedLogoIds().has(toolId)) return;
    this.failedLogoIds.update((current) => new Set(current).add(toolId));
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
}
