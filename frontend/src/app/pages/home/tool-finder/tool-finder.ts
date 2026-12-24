import { Component, computed, DestroyRef, inject, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { catchError, map, of, Subject, switchMap } from 'rxjs';
import type { MatchedAiTool, ToolMatchResponse } from '../../../models/tool-match';
import { AiToolService } from '../../../services/ai-tool.service';

type MatchToolsResult = { response: ToolMatchResponse } | { error: true };

@Component({
  imports: [RouterLink],
  selector: 'app-tool-finder',
  styleUrl: './tool-finder.scss',
  templateUrl: './tool-finder.html',
})
export class ToolFinder {
  private readonly aiToolService = inject(AiToolService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly matchRequests$ = new Subject<string>();

  readonly browseCatalog = output<Event>();

  readonly matchMinLength = 3;
  readonly matchMaxLength = 500;

  readonly matchQuery = signal('');
  readonly matchTouched = signal(false);
  readonly matchLoading = signal(false);
  readonly matchError = signal(false);
  readonly matchHasSearched = signal(false);
  readonly matchResults = signal<MatchedAiTool[]>([]);
  readonly lastSubmittedQuery = signal('');
  readonly failedLogoIds = signal<ReadonlySet<number>>(new Set());

  readonly matchTrimmedLength = computed(() => this.matchQuery().trim().length);
  readonly isMatchQueryValid = computed(
    () =>
      this.matchTrimmedLength() >= this.matchMinLength &&
      this.matchTrimmedLength() <= this.matchMaxLength,
  );
  readonly matchValidationMessage = computed(() => {
    if (!this.matchTouched()) return null;
    const trimmedLength = this.matchTrimmedLength();
    if (trimmedLength < this.matchMinLength) {
      return `Please describe your needs in at least ${this.matchMinLength} characters.`;
    }
    if (trimmedLength > this.matchMaxLength) {
      return `Description cannot exceed ${this.matchMaxLength} characters.`;
    }
    return null;
  });

  constructor() {
    this.matchRequests$
      .pipe(
        switchMap((query) => {
          this.matchLoading.set(true);
          this.matchError.set(false);
          this.matchHasSearched.set(true);
          this.lastSubmittedQuery.set(query);
          return this.aiToolService.matchTools(query).pipe(
            map((response) => ({ response }) as MatchToolsResult),
            catchError(() => of({ error: true } as MatchToolsResult)),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((result) => {
        this.matchLoading.set(false);
        if ('response' in result) {
          this.matchResults.set(result.response.items);
          this.matchError.set(false);
        } else {
          this.matchResults.set([]);
          this.matchError.set(true);
        }
      });
  }

  onMatchQueryInput(event: Event): void {
    this.matchQuery.set((event.target as HTMLTextAreaElement).value);
  }

  markMatchTouched(): void {
    this.matchTouched.set(true);
  }

  submitToolMatch(event?: Event): void {
    event?.preventDefault();
    this.matchTouched.set(true);
    if (this.matchLoading() || !this.isMatchQueryValid()) {
      return;
    }

    this.matchRequests$.next(this.matchQuery().trim());
  }

  retryToolMatch(): void {
    if (this.matchLoading()) return;
    const query = this.lastSubmittedQuery() || this.matchQuery().trim();
    if (query.length < this.matchMinLength || query.length > this.matchMaxLength) {
      return;
    }

    this.matchRequests$.next(query);
  }

  clearToolMatch(): void {
    this.matchQuery.set('');
    this.matchTouched.set(false);
    this.matchError.set(false);
    this.matchHasSearched.set(false);
    this.matchResults.set([]);
    this.lastSubmittedQuery.set('');
  }

  hasValidLogo(tool: { id: number; logoUrl: string | null }): boolean {
    return Boolean(tool.logoUrl?.trim()) && !this.failedLogoIds().has(tool.id);
  }

  markLogoFailed(toolId: number): void {
    this.failedLogoIds.update((ids) => {
      if (ids.has(toolId)) return ids;
      const next = new Set(ids);
      next.add(toolId);
      return next;
    });
  }
}
