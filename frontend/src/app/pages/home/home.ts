import { DOCUMENT } from '@angular/common';
import { Component, DestroyRef, effect, inject, OnInit } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AuthService } from '../../auth/auth.service';
import { RecommendationService } from '../../services/recommendation.service';

@Component({
  imports: [RouterLink],
  selector: 'app-home',
  styleUrl: './home.scss',
  templateUrl: './home.html',
})
export class Home implements OnInit {
  readonly auth = inject(AuthService);
  readonly recommendationService = inject(RecommendationService);
  private readonly route = inject(ActivatedRoute);
  private readonly document = inject(DOCUMENT);
  private readonly destroyRef = inject(DestroyRef);

  constructor() {
    effect(() => {
      const candidateAuth = (this.auth as { isAuthenticated?: (() => boolean) | boolean }).isAuthenticated;
      const isAuthenticated = typeof candidateAuth === 'function' ? candidateAuth() : Boolean(candidateAuth);
      const pref = this.recommendationService.preferences();

      if (isAuthenticated && pref?.hasConfiguredInterests) {
        void this.recommendationService.loadRecommendations();
      }
    });
  }

  ngOnInit(): void {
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

  retryRecommendations(): void {
    const pref = this.recommendationService.preferences();
    if (!pref) {
      void this.recommendationService.loadPreferences();
    } else {
      void this.recommendationService.loadRecommendations();
    }
  }
}
