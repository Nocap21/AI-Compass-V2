import { DOCUMENT } from '@angular/common';
import { Component, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { catchError, map, of, startWith, Subject, switchMap } from 'rxjs';
import type { ToolListItem } from '../../models/tool-list-item';
import { BrandLogoComponent } from '../../components/brand-logo/brand-logo';
import { AiToolService } from '../../services/ai-tool.service';
import { isModifiedNavigationClick, scrollDocumentToTop } from '../../utils/navigation-scroll';
import { ToolFinder } from './tool-finder/tool-finder';

type FeaturedToolsResult = { tools: ToolListItem[] } | { error: true };

@Component({
  imports: [RouterLink, ToolFinder, BrandLogoComponent],
  selector: 'app-home',
  styleUrl: './home.scss',
  templateUrl: './home.html',
})
export class Home implements OnInit {
  private readonly aiToolService = inject(AiToolService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly document = inject(DOCUMENT);
  private readonly destroyRef = inject(DestroyRef);
  private readonly featuredReload$ = new Subject<void>();

  readonly featuredTools = signal<ToolListItem[]>([]);
  readonly featuredLoading = signal(true);
  readonly featuredError = signal(false);
  readonly failedLogoIds = signal<ReadonlySet<number>>(new Set());

  ngOnInit(): void {
    this.featuredReload$
      .pipe(
        startWith(undefined),
        switchMap(() => {
          this.featuredLoading.set(true);
          this.featuredError.set(false);
          return this.aiToolService.getFeaturedTools().pipe(
            map((tools) => ({ tools }) as FeaturedToolsResult),
            catchError(() => of({ error: true } as FeaturedToolsResult)),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((result) => {
        this.featuredLoading.set(false);
        if ('tools' in result) {
          this.featuredTools.set(result.tools);
          this.featuredError.set(false);
        } else {
          this.featuredError.set(true);
        }
      });

    this.route.fragment
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((fragment) => {
        if (fragment === 'recommended-for-you') {
          this.scrollToRecommendations();
        }
      });
  }

  private scrollToRecommendations(): void {
    setTimeout(() => {
      const target = this.document.getElementById('recommended-for-you');
      if (target && typeof target.scrollIntoView === 'function') {
        target.scrollIntoView({ behavior: 'smooth', block: 'start' });
      }
    }, 0);
  }

  retryFeaturedTools(): void {
    this.featuredReload$.next();
  }

  async openCatalog(event: Event): Promise<void> {
    if (isModifiedNavigationClick(event)) return;
    event.preventDefault();

    const navigated = await this.router.navigate(['/ai-tools']);
    if (navigated) {
      scrollDocumentToTop(this.document);
      this.document.defaultView?.requestAnimationFrame?.(() => scrollDocumentToTop(this.document));
    }
  }

  hasValidLogo(tool: ToolListItem): boolean {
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
