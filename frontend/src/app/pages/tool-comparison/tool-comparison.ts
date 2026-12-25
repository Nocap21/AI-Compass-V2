import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectorRef, Component, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { catchError, forkJoin, map, of, Subject, switchMap, throwError } from 'rxjs';
import type { ToolDetail } from '../../models/tool-detail';
import { AiToolService } from '../../services/ai-tool.service';
import { ToolComparisonService } from '../../services/tool-comparison.service';

type ComparisonEntry = { slug: string; tool: ToolDetail } | { slug: string; unavailable: true };
type ComparisonLoadResult = { entries: ComparisonEntry[] } | { error: true };

@Component({
  imports: [RouterLink],
  selector: 'app-tool-comparison',
  styleUrl: './tool-comparison.scss',
  templateUrl: './tool-comparison.html',
})
export class ToolComparison implements OnInit {
  readonly comparison = inject(ToolComparisonService);
  private readonly aiToolService = inject(AiToolService);
  private readonly changeDetector = inject(ChangeDetectorRef);
  private readonly destroyRef = inject(DestroyRef);
  private readonly loadRequests$ = new Subject<string[]>();

  entries: ComparisonEntry[] = [];
  loading = false;
  error = false;
  readonly failedLogoIds = signal<ReadonlySet<number>>(new Set());

  ngOnInit(): void {
    this.loadRequests$
      .pipe(
        switchMap((slugs) => {
          this.entries = [];
          this.loading = slugs.length > 0;
          this.error = false;
          this.changeDetector.markForCheck();

          if (slugs.length === 0) return of({ entries: [] } as ComparisonLoadResult);

          return forkJoin(slugs.map((slug) =>
            this.aiToolService.getToolBySlug(slug).pipe(
              map((tool) => {
                this.comparison.updateName(tool.slug, tool.name);
                return { slug, tool } as ComparisonEntry;
              }),
              catchError((error: unknown) => {
                if (error instanceof HttpErrorResponse && error.status === 404) {
                  return of({ slug, unavailable: true } as ComparisonEntry);
                }
                return throwError(() => error);
              }),
            ),
          )).pipe(
            map((entries) => ({ entries }) as ComparisonLoadResult),
            catchError(() => of({ error: true } as ComparisonLoadResult)),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((result) => {
        this.loading = false;
        if ('entries' in result) {
          this.entries = result.entries;
          this.error = false;
        } else {
          this.entries = [];
          this.error = true;
        }
        this.changeDetector.markForCheck();
      });

    this.loadRequests$.next(this.comparison.getSelectedSlugs());
  }

  remove(slug: string): void {
    this.comparison.remove(slug);
    this.loadRequests$.next(this.comparison.getSelectedSlugs());
  }

  clearAll(): void {
    this.comparison.clear();
    this.loadRequests$.next([]);
  }

  retry(): void {
    this.loadRequests$.next(this.comparison.getSelectedSlugs());
  }

  hasLogo(tool: ToolDetail): boolean {
    return Boolean(tool.logoUrl?.trim()) && !this.failedLogoIds().has(tool.id);
  }

  markLogoFailed(toolId: number): void {
    if (this.failedLogoIds().has(toolId)) return;
    this.failedLogoIds.update((current) => new Set(current).add(toolId));
  }

  isAvailable(entry: ComparisonEntry): entry is { slug: string; tool: ToolDetail } {
    return 'tool' in entry;
  }
}
