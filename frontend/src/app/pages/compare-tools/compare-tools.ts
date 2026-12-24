import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { catchError, forkJoin, map, of, Subject, switchMap, throwError } from 'rxjs';
import type { ToolDetail } from '../../models/tool-detail';
import type { ToolListItem } from '../../models/tool-list-item';
import { AiToolService } from '../../services/ai-tool.service';

type CatalogLoadResult =
  | { tools: ToolListItem[] }
  | { error: true };

type ToolFetchResult =
  | { slug: string; tool: ToolDetail }
  | { slug: string; unavailable: true };

type CompareLoadResult =
  | { tools: [ToolDetail, ToolDetail] }
  | { unavailableSlugs: string[] }
  | { error: true };

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink],
  selector: 'app-compare-tools',
  styleUrl: './compare-tools.scss',
  templateUrl: './compare-tools.html',
})
export class CompareTools implements OnInit {
  private static readonly catalogPageSize = 100;

  private readonly aiToolService = inject(AiToolService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly catalogLoadRequests$ = new Subject<void>();
  private readonly compareRequests$ = new Subject<readonly [string, string]>();

  readonly catalogLoading = signal(true);
  readonly catalogError = signal(false);
  readonly tools = signal<ToolListItem[]>([]);

  readonly firstToolSlug = signal('');
  readonly secondToolSlug = signal('');
  readonly duplicateNotice = signal<string | null>(null);

  readonly comparing = signal(false);
  readonly compareError = signal(false);
  readonly unavailableNames = signal<string[]>([]);
  readonly comparedTools = signal<[ToolDetail, ToolDetail] | null>(null);
  readonly failedLogos = signal<ReadonlySet<number>>(new Set());

  readonly canCompare = computed(() => {
    const first = this.firstToolSlug();
    const second = this.secondToolSlug();
    if (!first || !second || first === second) return false;
    const availableSlugs = new Set(this.tools().map((tool) => tool.slug));
    return availableSlugs.has(first) && availableSlugs.has(second);
  });

  ngOnInit(): void {
    this.catalogLoadRequests$
      .pipe(
        switchMap(() => {
          this.catalogLoading.set(true);
          this.catalogError.set(false);
          return this.fetchAllPublishedTools().pipe(
            map((tools) => ({ tools }) as CatalogLoadResult),
            catchError(() => of({ error: true } as CatalogLoadResult)),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((result) => {
        this.catalogLoading.set(false);
        if ('tools' in result) {
          this.tools.set(result.tools);
          this.catalogError.set(false);
        } else {
          this.tools.set([]);
          this.catalogError.set(true);
        }
      });

    this.compareRequests$
      .pipe(
        switchMap(([firstSlug, secondSlug]) => {
          this.comparing.set(true);
          this.compareError.set(false);
          this.unavailableNames.set([]);
          this.comparedTools.set(null);

          return forkJoin([
            this.fetchToolDetailSafe(firstSlug),
            this.fetchToolDetailSafe(secondSlug),
          ]).pipe(
            map(([firstResult, secondResult]): CompareLoadResult => {
              const unavailable: string[] = [];
              if ('unavailable' in firstResult) unavailable.push(this.resolveToolLabel(firstResult.slug));
              if ('unavailable' in secondResult) unavailable.push(this.resolveToolLabel(secondResult.slug));
              if (unavailable.length > 0) {
                return { unavailableSlugs: unavailable };
              }
              return {
                tools: [
                  (firstResult as { slug: string; tool: ToolDetail }).tool,
                  (secondResult as { slug: string; tool: ToolDetail }).tool,
                ],
              };
            }),
            catchError(() => of({ error: true } as CompareLoadResult)),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((result) => {
        this.comparing.set(false);
        if ('tools' in result) {
          this.comparedTools.set(result.tools);
          this.compareError.set(false);
          this.unavailableNames.set([]);
        } else if ('unavailableSlugs' in result) {
          this.comparedTools.set(null);
          this.compareError.set(false);
          this.unavailableNames.set(result.unavailableSlugs);
        } else {
          this.comparedTools.set(null);
          this.compareError.set(true);
          this.unavailableNames.set([]);
        }
      });

    this.catalogLoadRequests$.next();
  }

  retryCatalog(): void {
    this.catalogLoadRequests$.next();
  }

  onFirstToolChange(event: Event): void {
    const select = event.target as HTMLSelectElement;
    const slug = select.value.trim();

    if (slug && slug === this.secondToolSlug()) {
      this.firstToolSlug.set('');
      select.value = '';
      this.duplicateNotice.set('Please select a tool different from the second selection.');
      this.resetComparisonState();
      return;
    }

    this.duplicateNotice.set(null);
    this.firstToolSlug.set(slug);
    this.resetComparisonState();
  }

  onSecondToolChange(event: Event): void {
    const select = event.target as HTMLSelectElement;
    const slug = select.value.trim();

    if (slug && slug === this.firstToolSlug()) {
      this.secondToolSlug.set('');
      select.value = '';
      this.duplicateNotice.set('Please select a tool different from the first selection.');
      this.resetComparisonState();
      return;
    }

    this.duplicateNotice.set(null);
    this.secondToolSlug.set(slug);
    this.resetComparisonState();
  }

  compare(): void {
    if (!this.canCompare()) return;
    this.duplicateNotice.set(null);
    this.compareRequests$.next([this.firstToolSlug(), this.secondToolSlug()]);
  }

  retryCompare(): void {
    this.compare();
  }

  chooseAgain(): void {
    this.firstToolSlug.set('');
    this.secondToolSlug.set('');
    this.duplicateNotice.set(null);
    this.resetComparisonState();
    this.catalogLoadRequests$.next();
  }

  hasValidLogo(tool: ToolDetail): boolean {
    return Boolean(tool.logoUrl?.trim()) && !this.failedLogos().has(tool.id);
  }

  markLogoFailed(toolId: number): void {
    if (this.failedLogos().has(toolId)) return;
    const updated = new Set(this.failedLogos());
    updated.add(toolId);
    this.failedLogos.set(updated);
  }

  private resetComparisonState(): void {
    this.comparing.set(false);
    this.compareError.set(false);
    this.unavailableNames.set([]);
    this.comparedTools.set(null);
  }

  private fetchAllPublishedTools() {
    return this.aiToolService
      .getTools({
        page: 1,
        pageSize: CompareTools.catalogPageSize,
        sortBy: 'name',
        sortDirection: 'asc',
      })
      .pipe(
        switchMap((firstPage) => {
          if (firstPage.totalPages <= 1) {
            return of(this.normalizeCatalogTools(firstPage.items));
          }

          const remainingPages = Array.from(
            { length: firstPage.totalPages - 1 },
            (_, index) => index + 2,
          );

          return forkJoin(
            remainingPages.map((page) =>
              this.aiToolService.getTools({
                page,
                pageSize: CompareTools.catalogPageSize,
                sortBy: 'name',
                sortDirection: 'asc',
              }),
            ),
          ).pipe(
            map((pages) => {
              const allItems = [
                ...firstPage.items,
                ...pages.flatMap((pageResponse) => pageResponse.items),
              ];
              return this.normalizeCatalogTools(allItems);
            }),
          );
        }),
      );
  }

  private normalizeCatalogTools(items: readonly ToolListItem[]): ToolListItem[] {
    const uniqueBySlug = new Map<string, ToolListItem>();
    for (const item of items) {
      if (!uniqueBySlug.has(item.slug)) {
        uniqueBySlug.set(item.slug, item);
      }
    }
    return Array.from(uniqueBySlug.values()).sort(
      (left, right) =>
        left.name.localeCompare(right.name, undefined, { sensitivity: 'base' }) ||
        left.id - right.id,
    );
  }

  private fetchToolDetailSafe(slug: string) {
    return this.aiToolService.getToolBySlug(slug).pipe(
      map((tool): ToolFetchResult => ({ slug, tool })),
      catchError((error: unknown) => {
        if (error instanceof HttpErrorResponse && error.status === 404) {
          return of({ slug, unavailable: true } as ToolFetchResult);
        }
        return throwError(() => error);
      }),
    );
  }

  private resolveToolLabel(slug: string): string {
    return this.tools().find((tool) => tool.slug === slug)?.name || slug;
  }
}
