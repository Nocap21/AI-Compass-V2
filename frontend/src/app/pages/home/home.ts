import { Component, effect, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../auth/auth.service';
import { RecommendationService } from '../../services/recommendation.service';

@Component({
  imports: [RouterLink],
  selector: 'app-home',
  styleUrl: './home.scss',
  templateUrl: './home.html',
})
export class Home {
  readonly auth = inject(AuthService);
  readonly recommendationService = inject(RecommendationService);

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

  retryRecommendations(): void {
    const pref = this.recommendationService.preferences();
    if (!pref) {
      void this.recommendationService.loadPreferences();
    } else {
      void this.recommendationService.loadRecommendations();
    }
  }
}
