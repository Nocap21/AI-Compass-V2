import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { catchError, from, map, mergeMap, of, Subject, switchMap, throwError, toArray } from 'rxjs';
import { AuthService } from '../../auth/auth.service';
import type { ToolDetail } from '../../models/tool-detail';
import { AiToolService } from '../../services/ai-tool.service';
import { ToolBookmarkService } from '../../services/tool-bookmark.service';

type BookmarkToolCard = Pick<
  ToolDetail,
  'id' | 'name' | 'slug' | 'shortDescription' | 'officialUrl' | 'logoUrl' | 'category'
>;
type BookmarkEntry = { slug: string; tool: BookmarkToolCard } | { slug: string; unavailable: true };
type BookmarkLoadResult = { entries: BookmarkEntry[] } | { error: true };

@Component({
  imports: [RouterLink],
  selector: 'app-bookmarks',
  styleUrl: './bookmarks.scss',
  templateUrl: './bookmarks.html',
})
export class Bookmarks implements OnInit {
  readonly auth = inject(AuthService);
  readonly bookmarks = inject(ToolBookmarkService);
  private readonly aiToolService = inject(AiToolService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly loadRequests$ = new Subject<string[]>();

  private readonly anonymousEntries = signal<BookmarkEntry[]>([]);
  private readonly anonymousLoading = signal(false);
  private readonly anonymousError = signal(false);
  readonly failedLogoIds = signal<ReadonlySet<number>>(new Set());

  readonly entries = computed<BookmarkEntry[]>(() =>
    this.auth.isAuthenticated()
      ? this.bookmarks.serverItems().map((item) => ({ slug: item.slug, tool: item }))
      : this.anonymousEntries(),
  );
  readonly loading = computed(() =>
    this.auth.isAuthenticated() ? this.bookmarks.loading() : this.anonymousLoading(),
  );
  readonly error = computed(() =>
    this.auth.isAuthenticated() ? this.bookmarks.error() : this.anonymousError(),
  );

  ngOnInit(): void {
    this.loadRequests$
      .pipe(
        switchMap((slugs) => {
          this.anonymousEntries.set([]);
          this.anonymousLoading.set(slugs.length > 0);
          this.anonymousError.set(false);
          if (slugs.length === 0) return of({ entries: [] } as BookmarkLoadResult);

          return from(slugs).pipe(
            mergeMap((slug, index) => this.aiToolService.getToolBySlug(slug).pipe(
              map((tool) => ({ index, entry: { slug, tool } as BookmarkEntry })),
              catchError((error: unknown) => {
                if (error instanceof HttpErrorResponse && error.status === 404) {
                  return of({ index, entry: { slug, unavailable: true } as BookmarkEntry });
                }
                return throwError(() => error);
              }),
            ), 4),
            toArray(),
            map((indexed) => ({
              entries: indexed.sort((left, right) => left.index - right.index).map(({ entry }) => entry),
            }) as BookmarkLoadResult),
            catchError(() => of({ error: true } as BookmarkLoadResult)),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((result) => {
        this.anonymousLoading.set(false);
        if ('entries' in result) {
          this.anonymousEntries.set(result.entries);
          this.anonymousError.set(false);
        } else {
          this.anonymousEntries.set([]);
          this.anonymousError.set(true);
        }
      });

    if (!this.auth.isAuthenticated()) {
      this.loadRequests$.next(this.bookmarks.getBookmarkedSlugs());
    }
  }

  hasLogo(tool: BookmarkToolCard): boolean {
    return Boolean(tool.logoUrl?.trim()) && !this.failedLogoIds().has(tool.id);
  }

  markLogoFailed(toolId: number): void {
    if (this.failedLogoIds().has(toolId)) return;
    this.failedLogoIds.update((current) => new Set(current).add(toolId));
  }

  remove(slug: string): void {
    this.bookmarks.remove(slug);
    if (!this.auth.isAuthenticated()) {
      this.anonymousEntries.update((items) => items.filter((entry) => entry.slug !== slug));
    }
  }

  clearAll(): void {
    this.bookmarks.clear();
    if (!this.auth.isAuthenticated()) {
      this.loadRequests$.next([]);
    }
  }

  retry(): void {
    if (this.auth.isAuthenticated()) {
      void this.bookmarks.reloadServerBookmarks();
    } else {
      this.loadRequests$.next(this.bookmarks.getBookmarkedSlugs());
    }
  }

  retrySync(): void {
    void this.bookmarks.retryMigration();
  }

  isAvailable(entry: BookmarkEntry): entry is { slug: string; tool: BookmarkToolCard } {
    return 'tool' in entry;
  }
}
