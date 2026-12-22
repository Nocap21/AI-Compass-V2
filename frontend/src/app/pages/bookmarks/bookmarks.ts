import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectorRef, Component, DestroyRef, inject, OnInit } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { catchError, from, map, mergeMap, of, Subject, switchMap, throwError, toArray } from 'rxjs';
import type { ToolDetail } from '../../models/tool-detail';
import { AiToolService } from '../../services/ai-tool.service';
import { ToolBookmarkService } from '../../services/tool-bookmark.service';

type BookmarkEntry = { slug: string; tool: ToolDetail } | { slug: string; unavailable: true };
type IndexedBookmarkEntry = { index: number; entry: BookmarkEntry };
type BookmarkLoadResult = { entries: BookmarkEntry[] } | { error: true };

@Component({
  imports: [RouterLink],
  selector: 'app-bookmarks',
  styleUrl: './bookmarks.scss',
  templateUrl: './bookmarks.html',
})
export class Bookmarks implements OnInit {
  readonly bookmarks = inject(ToolBookmarkService);
  private readonly aiToolService = inject(AiToolService);
  private readonly changeDetector = inject(ChangeDetectorRef);
  private readonly destroyRef = inject(DestroyRef);
  private readonly loadRequests$ = new Subject<string[]>();

  entries: BookmarkEntry[] = [];
  loading = false;
  error = false;

  ngOnInit(): void {
    this.loadRequests$
      .pipe(
        switchMap((slugs) => {
          this.entries = [];
          this.loading = slugs.length > 0;
          this.error = false;
          this.changeDetector.markForCheck();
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

    this.loadRequests$.next(this.bookmarks.getBookmarkedSlugs());
  }

  remove(slug: string): void {
    this.bookmarks.remove(slug);
    this.entries = this.entries.filter((entry) => entry.slug !== slug);
    this.changeDetector.markForCheck();
  }

  clearAll(): void {
    this.bookmarks.clear();
    this.loadRequests$.next([]);
  }

  retry(): void {
    this.loadRequests$.next(this.bookmarks.getBookmarkedSlugs());
  }

  isAvailable(entry: BookmarkEntry): entry is { slug: string; tool: ToolDetail } {
    return 'tool' in entry;
  }
}
