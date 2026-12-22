import { Injectable, signal } from '@angular/core';

@Injectable({ providedIn: 'root' })
export class ToolComparisonService {
  static readonly storageKey = 'ai-compass:tool-comparison:slugs:v1';
  static readonly maxTools = 2;

  private readonly slugs = signal<string[]>(this.readStoredSlugs());
  readonly selectedSlugs = this.slugs.asReadonly();

  add(slug: string): 'added' | 'duplicate' | 'limit' | 'invalid' {
    if (!slug || !slug.trim()) return 'invalid';
    const selected = this.slugs();
    if (selected.includes(slug)) return 'duplicate';
    if (selected.length >= ToolComparisonService.maxTools) return 'limit';
    this.update([...selected, slug]);
    return 'added';
  }

  remove(slug: string): void {
    const selected = this.slugs();
    if (!selected.includes(slug)) return;
    this.update(selected.filter((item) => item !== slug));
  }

  clear(): void {
    if (this.slugs().length === 0) return;
    this.update([]);
  }

  isSelected(slug: string): boolean {
    return this.slugs().includes(slug);
  }

  getSelectedSlugs(): string[] {
    return [...this.slugs()];
  }

  private update(slugs: string[]): void {
    this.slugs.set(slugs);
    try {
      globalThis.localStorage?.setItem(ToolComparisonService.storageKey, JSON.stringify(slugs));
    } catch {
      // Keep the in-memory selection usable when browser storage is unavailable.
    }
  }

  private readStoredSlugs(): string[] {
    try {
      const stored = globalThis.localStorage?.getItem(ToolComparisonService.storageKey);
      if (!stored) return [];
      const parsed: unknown = JSON.parse(stored);
      if (!Array.isArray(parsed)) return [];
      return [...new Set(parsed.filter((slug): slug is string => typeof slug === 'string' && slug.trim().length > 0))]
        .slice(0, ToolComparisonService.maxTools);
    } catch {
      return [];
    }
  }
}
