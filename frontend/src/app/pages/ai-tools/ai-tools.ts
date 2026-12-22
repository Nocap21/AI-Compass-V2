import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectorRef, Component, DestroyRef, inject, OnInit } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { catchError, distinctUntilChanged, map, of, startWith, Subject, switchMap, timer } from 'rxjs';
import { CategoryService } from '../../services/category.service';
import { AiToolService } from '../../services/ai-tool.service';
import { ToolComparisonService } from '../../services/tool-comparison.service';
import { ToolBookmarkService } from '../../services/tool-bookmark.service';
import type { Category } from '../../models/category';
import type { PagedResponse } from '../../models/paged-response';
import type { ToolListItem } from '../../models/tool-list-item';
import type { SortDirection, ToolListQuery, ToolSortBy } from '../../models/tool-list-query';

type ToolRequestResult =
  | { response: PagedResponse<ToolListItem> }
  | { error: unknown };

interface QueryChange {
  query: ToolListQuery;
  debounce: boolean;
  force: boolean;
}

@Component({
  imports: [RouterLink],
  selector: 'app-ai-tools',
  styleUrl: './ai-tools.scss',
  templateUrl: './ai-tools.html',
})
export class AiTools implements OnInit {
  readonly comparison = inject(ToolComparisonService);
  readonly bookmarks = inject(ToolBookmarkService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly categoryService = inject(CategoryService);
  private readonly aiToolService = inject(AiToolService);
  private readonly changeDetector = inject(ChangeDetectorRef);
  private readonly destroyRef = inject(DestroyRef);
  private readonly queryChanges$ = new Subject<QueryChange>();
  private readonly categoryReload$ = new Subject<void>();

  categories: Category[] = [];
  categoriesLoading = true;
  categoriesError = false;

  tools: ToolListItem[] = [];
  loading = true;
  error = false;
  page = 1;
  readonly pageSizeOptions = [10, 20, 50, 100];
  pageSize = 20;
  totalCount = 0;
  totalPages = 0;

  searchTerm = '';
  selectedCategoryId: number | null = null;
  sortBy: ToolSortBy = 'name';
  sortDirection: SortDirection = 'asc';
  replacingSlug: string | null = null;

  ngOnInit(): void {
    this.restoreCatalogState();

    this.categoryReload$
      .pipe(
        startWith(undefined),
        switchMap(() => {
          this.categoriesLoading = true;
          this.categoriesError = false;
          return this.categoryService.getCategories().pipe(
            map((categories) => ({ categories }) as const),
            catchError(() => of({ categoriesError: true } as const)),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((result) => {
        this.categoriesLoading = false;
        if ('categories' in result) {
          this.categories = result.categories;
          this.categoriesError = false;
        } else {
          this.categoriesError = true;
        }
        this.changeDetector.markForCheck();
      });

    this.queryChanges$
      .pipe(
        startWith({ query: this.buildQuery(), debounce: false, force: false }),
        distinctUntilChanged((previous, current) =>
          !current.force && this.queriesEqual(previous.query, current.query),
        ),
        switchMap(({ query, debounce }) => {
          this.loading = true;
          this.error = false;
          this.changeDetector.markForCheck();
          return (debounce ? timer(300) : of(0)).pipe(
            switchMap(() =>
              this.aiToolService.getTools(query).pipe(
                map((response) => ({ response }) as ToolRequestResult),
                catchError((error: unknown) => of({ error } as ToolRequestResult)),
              ),
            ),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((result) => {
        this.loading = false;
        if ('response' in result) {
          this.tools = result.response.items;
          this.page = result.response.page;
          this.pageSize = result.response.pageSize;
          this.totalCount = result.response.totalCount;
          this.totalPages = result.response.totalPages;
          this.error = false;
        } else {
          this.error = true;
        }
        this.changeDetector.markForCheck();
      });
  }

  loadCategories(): void {
    this.categoryReload$.next();
  }

  selectCategory(categoryId: number | null): void {
    if (this.selectedCategoryId === categoryId) return;
    this.selectedCategoryId = categoryId;
    this.page = 1;
    this.emitQuery();
  }

  clearSearch(): void {
    if (!this.searchTerm) return;
    this.searchTerm = '';
    this.page = 1;
    this.emitQuery();
  }

  resetFilters(): void {
    if (!this.searchTerm && this.selectedCategoryId === null) return;
    this.searchTerm = '';
    this.selectedCategoryId = null;
    this.page = 1;
    this.emitQuery();
  }

  updateSearch(event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    if (this.searchTerm === value) return;
    this.searchTerm = value;
    this.page = 1;
    this.emitQuery(true);
  }

  updateSortBy(event: Event): void {
    const value = (event.target as HTMLSelectElement).value;
    if (value !== 'name' && value !== 'createdAt') return;
    if (this.sortBy === value) return;
    this.sortBy = value;
    this.page = 1;
    this.emitQuery();
  }

  updateSortDirection(event: Event): void {
    const value = (event.target as HTMLSelectElement).value;
    if (value !== 'asc' && value !== 'desc') return;
    if (this.sortDirection === value) return;
    this.sortDirection = value;
    this.page = 1;
    this.emitQuery();
  }

  updatePageSize(event: Event): void {
    const value = Number((event.target as HTMLSelectElement).value);
    if (!this.pageSizeOptions.includes(value) || this.pageSize === value) return;
    this.pageSize = value;
    this.page = 1;
    this.emitQuery();
  }

  goToPage(page: number): void {
    if (page < 1 || page > this.totalPages || page === this.page) return;
    this.page = page;
    this.emitQuery();
  }

  retryTools(): void {
    this.emitQuery(false, true);
  }

  toggleComparison(slug: string, name?: string): void {
    if (
      this.replacingSlug &&
      this.comparison.isSelected(this.replacingSlug) &&
      slug !== this.replacingSlug &&
      !this.comparison.isSelected(slug)
    ) {
      const result = this.comparison.replace(this.replacingSlug, slug, name);
      if (result === 'replaced') {
        this.replacingSlug = null;
        void this.router.navigate(['/compare']);
        return;
      }
    }

    if (this.comparison.isSelected(slug)) this.comparison.remove(slug);
    else this.comparison.add(slug, name);
  }

  cancelReplace(): void {
    this.replacingSlug = null;
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { replace: null },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }

  clearComparison(): void {
    this.comparison.clear();
  }

  toggleBookmark(slug: string): void {
    this.bookmarks.toggle(slug);
  }

  private emitQuery(debounce = false, force = false): void {
    this.syncCatalogUrl();
    this.queryChanges$.next({ query: this.buildQuery(), debounce, force });
  }

  private restoreCatalogState(): void {
    const params = this.route.snapshot.queryParamMap;
    const page = Number(params.get('page'));
    const pageSize = Number(params.get('pageSize'));
    const categoryId = Number(params.get('categoryId'));
    const sortBy = params.get('sortBy');
    const sortDirection = params.get('sortDirection');

    this.searchTerm = (params.get('search') ?? '').slice(0, 100);
    if (Number.isInteger(page) && page >= 1 && page <= 1_000_000) this.page = page;
    if (this.pageSizeOptions.includes(pageSize)) this.pageSize = pageSize;
    if (Number.isInteger(categoryId) && categoryId > 0 && categoryId <= 2_147_483_647) {
      this.selectedCategoryId = categoryId;
    }
    if (sortBy === 'name' || sortBy === 'createdAt') this.sortBy = sortBy;
    if (sortDirection === 'asc' || sortDirection === 'desc') this.sortDirection = sortDirection;
    const replaceParam = params.get('replace')?.trim() || null;
    this.replacingSlug = replaceParam && this.comparison.isSelected(replaceParam) ? replaceParam : null;
  }

  private syncCatalogUrl(): void {
    const queryParams: Record<string, string | number | null> = {
      search: this.searchTerm.trim() || null,
      categoryId: this.selectedCategoryId,
      page: this.page === 1 ? null : this.page,
      pageSize: this.pageSize === 20 ? null : this.pageSize,
      sortBy: this.sortBy === 'name' ? null : this.sortBy,
      sortDirection: this.sortDirection === 'asc' ? null : this.sortDirection,
    };
    if (this.replacingSlug) {
      queryParams['replace'] = this.replacingSlug;
    }

    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams,
      replaceUrl: true,
    });
  }

  private buildQuery(): ToolListQuery {
    return {
      page: this.page,
      pageSize: this.pageSize,
      search: this.searchTerm,
      categoryId: this.selectedCategoryId,
      sortBy: this.sortBy,
      sortDirection: this.sortDirection,
    };
  }

  private queriesEqual(left: ToolListQuery, right: ToolListQuery): boolean {
    return left.page === right.page &&
      left.pageSize === right.pageSize &&
      left.search?.trim() === right.search?.trim() &&
      left.categoryId === right.categoryId &&
      left.sortBy === right.sortBy &&
      left.sortDirection === right.sortDirection;
  }
}
