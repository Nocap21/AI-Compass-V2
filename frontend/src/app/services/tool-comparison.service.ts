import { computed, Injectable, signal } from '@angular/core';

export interface ComparisonSelection {
  slug: string;
  name?: string;
}

@Injectable({ providedIn: 'root' })
export class ToolComparisonService {
  static readonly storageKey = 'ai-compass:tool-comparison:slugs:v1';
  static readonly maxTools = 2;

  private readonly selections = signal<ComparisonSelection[]>(this.readStoredSelections());
  readonly selectedTools = this.selections.asReadonly();
  readonly selectedSlugs = computed(() => this.selections().map((item) => item.slug));
  readonly count = computed(() => this.selections().length);
  readonly canCompare = computed(() => this.selections().length === ToolComparisonService.maxTools);

  add(slug: string, name?: string): 'added' | 'duplicate' | 'limit' | 'invalid' {
    const normalizedSlug = slug?.trim();
    if (!normalizedSlug) return 'invalid';

    const selected = this.selections();
    if (selected.some((item) => item.slug === normalizedSlug)) return 'duplicate';
    if (selected.length >= ToolComparisonService.maxTools) return 'limit';

    const normalizedName = name?.trim() || undefined;
    this.update([...selected, { slug: normalizedSlug, name: normalizedName }]);
    return 'added';
  }

  remove(slug: string): void {
    const normalizedSlug = slug?.trim();
    if (!normalizedSlug) return;
    const selected = this.selections();
    if (!selected.some((item) => item.slug === normalizedSlug)) return;
    this.update(selected.filter((item) => item.slug !== normalizedSlug));
  }

  replace(
    existingSlug: string,
    newSlug: string,
    newName?: string,
  ): 'replaced' | 'duplicate' | 'not-found' | 'invalid' {
    const normalizedExisting = existingSlug?.trim();
    const normalizedNew = newSlug?.trim();
    if (!normalizedExisting || !normalizedNew) return 'invalid';

    const selected = this.selections();
    const targetIndex = selected.findIndex((item) => item.slug === normalizedExisting);
    if (targetIndex === -1) return 'not-found';

    if (
      normalizedExisting !== normalizedNew &&
      selected.some((item) => item.slug === normalizedNew)
    ) {
      return 'duplicate';
    }

    const normalizedName = newName?.trim() || undefined;
    const next = selected.map((item, index) =>
      index === targetIndex ? { slug: normalizedNew, name: normalizedName } : item,
    );
    this.update(next);
    return 'replaced';
  }

  updateName(slug: string, name: string): void {
    const normalizedSlug = slug?.trim();
    const normalizedName = name?.trim();
    if (!normalizedSlug || !normalizedName) return;

    const current = this.selections();
    const target = current.find((item) => item.slug === normalizedSlug);
    if (!target || target.name === normalizedName) return;

    this.update(
      current.map((item) =>
        item.slug === normalizedSlug ? { ...item, name: normalizedName } : item,
      ),
    );
  }

  clear(): void {
    if (this.selections().length === 0) return;
    this.update([]);
  }

  isSelected(slug: string): boolean {
    return this.selections().some((item) => item.slug === slug);
  }

  getSelectedSlugs(): string[] {
    return this.selections().map((item) => item.slug);
  }

  private update(selections: ComparisonSelection[]): void {
    this.selections.set(selections);
    try {
      globalThis.sessionStorage?.setItem(
        ToolComparisonService.storageKey,
        JSON.stringify(selections),
      );
    } catch {
      // Keep the in-memory selection usable when browser storage is unavailable.
    }
  }

  private readStoredSelections(): ComparisonSelection[] {
    try {
      const stored = globalThis.sessionStorage?.getItem(ToolComparisonService.storageKey);
      if (!stored) return [];
      const parsed: unknown = JSON.parse(stored);
      if (!Array.isArray(parsed)) return [];

      const seen = new Set<string>();
      const valid: ComparisonSelection[] = [];

      for (const entry of parsed) {
        if (typeof entry === 'string') {
          const slug = entry.trim();
          if (slug && !seen.has(slug)) {
            seen.add(slug);
            valid.push({ slug });
          }
        } else if (entry && typeof entry === 'object' && 'slug' in entry) {
          const rawSlug = (entry as { slug?: unknown }).slug;
          const rawName = (entry as { name?: unknown }).name;
          if (typeof rawSlug === 'string') {
            const slug = rawSlug.trim();
            if (slug && !seen.has(slug)) {
              seen.add(slug);
              const name = typeof rawName === 'string' && rawName.trim() ? rawName.trim() : undefined;
              valid.push({ slug, name });
            }
          }
        }
        if (valid.length >= ToolComparisonService.maxTools) break;
      }

      return valid;
    } catch {
      return [];
    }
  }
}
