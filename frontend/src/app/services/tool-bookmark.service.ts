import { computed, Injectable, signal } from '@angular/core';

@Injectable({ providedIn: 'root' })
export class ToolBookmarkService {
  static readonly storageKey = 'ai-compass:tool-bookmarks:slugs:v1';

  private readonly slugs = signal<string[]>(this.readStoredSlugs());
  readonly bookmarkedSlugs = this.slugs.asReadonly();
  readonly count = computed(() => this.slugs().length);

  add(slug: string): 'added' | 'duplicate' | 'invalid' {
    const normalized = slug?.trim();
    if (!normalized) return 'invalid';
    if (this.slugs().includes(normalized)) return 'duplicate';
    this.update([...this.slugs(), normalized]);
    return 'added';
  }

  remove(slug: string): void {
    const selected = this.slugs();
    if (!selected.includes(slug)) return;
    this.update(selected.filter((item) => item !== slug));
  }

  toggle(slug: string): boolean {
    if (this.isBookmarked(slug)) {
      this.remove(slug);
      return false;
    }
    return this.add(slug) === 'added';
  }

  clear(): void {
    if (this.slugs().length === 0) return;
    this.update([]);
  }

  isBookmarked(slug: string): boolean {
    return this.slugs().includes(slug);
  }

  getBookmarkedSlugs(): string[] {
    return [...this.slugs()];
  }

  private update(slugs: string[]): void {
    this.slugs.set(slugs);
    try {
      globalThis.localStorage?.setItem(ToolBookmarkService.storageKey, JSON.stringify(slugs));
    } catch {
      // Keep in-memory bookmarks usable when browser storage is unavailable.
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
