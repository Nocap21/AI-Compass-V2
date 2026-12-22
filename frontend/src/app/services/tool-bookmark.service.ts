import { HttpClient, HttpContext, HttpErrorResponse } from '@angular/common/http';
import { computed, effect, inject, Injectable, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { AUTHENTICATED_API_REQUEST } from '../auth/auth-http-context';
import { AuthService } from '../auth/auth.service';
import { API_BASE_URL } from '../config/api.config';
import type { BookmarkImportResponse, BookmarkItem } from '../models/bookmark';

@Injectable({ providedIn: 'root' })
export class ToolBookmarkService {
  static readonly storageKey = 'ai-compass:tool-bookmarks:slugs:v1';

  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly bookmarksUrl = `${API_BASE_URL.replace(/\/$/, '')}/bookmarks`;
  private readonly authContext = new HttpContext().set(AUTHENTICATED_API_REQUEST, true);

  private readonly anonymousSlugs = signal<string[]>(this.readStoredSlugs());
  private readonly serverBookmarks = signal<BookmarkItem[]>([]);
  private activeUserId: string | null = null;
  private syncGeneration = 0;

  readonly loading = signal(false);
  readonly error = signal(false);
  readonly migrating = signal(false);
  readonly migrationError = signal(false);

  readonly serverItems = this.serverBookmarks.asReadonly();
  readonly bookmarkedSlugs = computed(() =>
    this.readIsAuthenticated()
      ? this.serverBookmarks().map((item) => item.slug)
      : this.anonymousSlugs(),
  );
  readonly count = computed(() => this.bookmarkedSlugs().length);

  constructor() {
    effect(() => {
      const isAuthenticated = this.readIsAuthenticated();
      const userId = this.readCurrentUserId();

      if (!isAuthenticated || !userId) {
        if (this.activeUserId !== null) {
          this.syncGeneration++;
          this.activeUserId = null;
          this.serverBookmarks.set([]);
          this.loading.set(false);
          this.error.set(false);
          this.migrating.set(false);
          this.migrationError.set(false);
          this.anonymousSlugs.set(this.readStoredSlugs());
        }
        return;
      }

      if (this.activeUserId !== userId) {
        this.activeUserId = userId;
        this.serverBookmarks.set([]);
        this.error.set(false);
        this.migrationError.set(false);
        void this.syncForAuthenticatedUser(userId);
      }
    });
  }

  add(slug: string): 'added' | 'duplicate' | 'invalid' {
    const normalized = slug?.trim();
    if (!normalized) return 'invalid';

    if (!this.auth.isAuthenticated()) {
      if (this.anonymousSlugs().includes(normalized)) return 'duplicate';
      this.updateAnonymous([...this.anonymousSlugs(), normalized]);
      return 'added';
    }

    if (this.serverBookmarks().some((item) => item.slug === normalized)) {
      return 'duplicate';
    }

    const userId = this.activeUserId;
    const optimisticItem: BookmarkItem = {
      id: 0,
      name: normalized,
      slug: normalized,
      shortDescription: '',
      officialUrl: '',
      logoUrl: null,
      category: null,
      createdAt: new Date().toISOString(),
      bookmarkedAt: new Date().toISOString(),
    };
    this.serverBookmarks.update((items) => [optimisticItem, ...items]);

    void firstValueFrom(
      this.http.post<BookmarkItem>(
        `${this.bookmarksUrl}/${encodeURIComponent(normalized)}`,
        {},
        { context: this.authContext },
      ),
    )
      .then((saved) => {
        if (this.activeUserId !== userId) return;
        this.serverBookmarks.update((items) =>
          items.map((item) => (item.slug === normalized ? saved : item)),
        );
      })
      .catch(() => {
        if (this.activeUserId !== userId) return;
        this.serverBookmarks.update((items) => items.filter((item) => item.slug !== normalized));
      });

    return 'added';
  }

  remove(slug: string): void {
    const normalized = slug?.trim();
    if (!normalized) return;

    if (!this.auth.isAuthenticated()) {
      const selected = this.anonymousSlugs();
      if (!selected.includes(normalized)) return;
      this.updateAnonymous(selected.filter((item) => item !== normalized));
      return;
    }

    const previous = this.serverBookmarks();
    const target = previous.find((item) => item.slug === normalized);
    if (!target) return;

    const userId = this.activeUserId;
    this.serverBookmarks.set(previous.filter((item) => item.slug !== normalized));

    void firstValueFrom(
      this.http.delete<void>(`${this.bookmarksUrl}/${encodeURIComponent(normalized)}`, {
        context: this.authContext,
      }),
    ).catch((err: unknown) => {
      if (this.activeUserId !== userId) return;
      if (err instanceof HttpErrorResponse && err.status === 404) return;
      this.serverBookmarks.update((items) =>
        items.some((item) => item.slug === normalized) ? items : [target, ...items],
      );
    });
  }

  toggle(slug: string): boolean {
    if (this.isBookmarked(slug)) {
      this.remove(slug);
      return false;
    }
    return this.add(slug) === 'added';
  }

  clear(): void {
    if (!this.auth.isAuthenticated()) {
      if (this.anonymousSlugs().length === 0) return;
      this.updateAnonymous([]);
      return;
    }

    const previous = this.serverBookmarks();
    if (previous.length === 0) return;

    const userId = this.activeUserId;
    this.serverBookmarks.set([]);

    void Promise.allSettled(
      previous.map((item) =>
        firstValueFrom(
          this.http.delete<void>(`${this.bookmarksUrl}/${encodeURIComponent(item.slug)}`, {
            context: this.authContext,
          }),
        ),
      ),
    ).then((results) => {
      if (this.activeUserId !== userId) return;
      const failedItems = previous.filter((_, index) => {
        const result = results[index];
        if (result.status === 'fulfilled') return false;
        const reason = result.reason;
        return !(reason instanceof HttpErrorResponse && reason.status === 404);
      });
      if (failedItems.length > 0) {
        this.serverBookmarks.update((current) => {
          const existing = new Set(current.map((item) => item.slug));
          return [...current, ...failedItems.filter((item) => !existing.has(item.slug))];
        });
      }
    });
  }

  isBookmarked(slug: string): boolean {
    return this.bookmarkedSlugs().includes(slug);
  }

  getBookmarkedSlugs(): string[] {
    return [...this.bookmarkedSlugs()];
  }

  async reloadServerBookmarks(): Promise<void> {
    const userId = this.activeUserId;
    if (!this.auth.isAuthenticated() || !userId) return;

    const generation = ++this.syncGeneration;
    this.loading.set(true);
    this.error.set(false);
    try {
      const items = await firstValueFrom(
        this.http.get<BookmarkItem[]>(this.bookmarksUrl, { context: this.authContext }),
      );
      if (this.syncGeneration !== generation || this.activeUserId !== userId) return;
      this.serverBookmarks.set(items);
      this.error.set(false);
    } catch {
      if (this.syncGeneration !== generation || this.activeUserId !== userId) return;
      this.error.set(true);
    } finally {
      if (this.syncGeneration === generation && this.activeUserId === userId) {
        this.loading.set(false);
      }
    }
  }

  async retryMigration(): Promise<boolean> {
    const userId = this.activeUserId;
    if (!this.auth.isAuthenticated() || !userId) return false;
    return this.syncForAuthenticatedUser(userId);
  }

  private async syncForAuthenticatedUser(userId: string): Promise<boolean> {
    const generation = ++this.syncGeneration;
    const pendingAnonymous = this.readStoredSlugs();

    if (pendingAnonymous.length > 0) {
      this.migrating.set(true);
      this.loading.set(true);
      this.migrationError.set(false);
      this.error.set(false);
      try {
        const response = await firstValueFrom(
          this.http.post<BookmarkImportResponse>(
            `${this.bookmarksUrl}/import`,
            { slugs: pendingAnonymous },
            { context: this.authContext },
          ),
        );
        if (this.syncGeneration !== generation || this.activeUserId !== userId) return false;
        this.serverBookmarks.set(response.bookmarks);
        this.clearStoredSlugs();
        this.anonymousSlugs.set([]);
        this.migrationError.set(false);
        this.error.set(false);
        return true;
      } catch {
        if (this.syncGeneration !== generation || this.activeUserId !== userId) return false;
        // Retain localStorage so migration remains retryable.
        this.migrationError.set(true);
        await this.loadServerBookmarksInternal(userId, generation);
        return false;
      } finally {
        if (this.syncGeneration === generation && this.activeUserId === userId) {
          this.migrating.set(false);
          this.loading.set(false);
        }
      }
    }

    this.loading.set(true);
    this.error.set(false);
    await this.loadServerBookmarksInternal(userId, generation);
    if (this.syncGeneration === generation && this.activeUserId === userId) {
      this.loading.set(false);
    }
    return true;
  }

  private async loadServerBookmarksInternal(userId: string, generation: number): Promise<void> {
    try {
      const items = await firstValueFrom(
        this.http.get<BookmarkItem[]>(this.bookmarksUrl, { context: this.authContext }),
      );
      if (this.syncGeneration !== generation || this.activeUserId !== userId) return;
      this.serverBookmarks.set(items);
      this.error.set(false);
    } catch {
      if (this.syncGeneration !== generation || this.activeUserId !== userId) return;
      this.error.set(true);
    }
  }

  private readIsAuthenticated(): boolean {
    const candidate = (this.auth as { isAuthenticated?: (() => boolean) | boolean }).isAuthenticated;
    return typeof candidate === 'function' ? candidate() : Boolean(candidate);
  }

  private readCurrentUserId(): string | null {
    const candidate = (this.auth as { currentUser?: (() => { id?: string } | null) | { id?: string } | null }).currentUser;
    const user = typeof candidate === 'function' ? candidate() : candidate;
    return user?.id ?? null;
  }

  private updateAnonymous(slugs: string[]): void {
    this.anonymousSlugs.set(slugs);
    try {
      globalThis.localStorage?.setItem(ToolBookmarkService.storageKey, JSON.stringify(slugs));
    } catch {
      // Keep in-memory bookmarks usable when browser storage is unavailable.
    }
  }

  private clearStoredSlugs(): void {
    try {
      globalThis.localStorage?.removeItem(ToolBookmarkService.storageKey);
    } catch {
      // Ignore storage errors after server confirmation.
    }
  }

  private readStoredSlugs(): string[] {
    try {
      const stored = globalThis.localStorage?.getItem(ToolBookmarkService.storageKey);
      if (!stored) return [];
      const parsed: unknown = JSON.parse(stored);
      if (!Array.isArray(parsed)) return [];
      return [...new Set(
        parsed
          .filter((slug): slug is string => typeof slug === 'string')
          .map((slug) => slug.trim())
          .filter(Boolean),
      )];
    } catch {
      return [];
    }
  }
}
