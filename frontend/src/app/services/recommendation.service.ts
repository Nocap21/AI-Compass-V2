import { HttpClient, HttpContext } from '@angular/common/http';
import { computed, effect, inject, Injectable, signal } from '@angular/core';
import { firstValueFrom, Observable } from 'rxjs';
import { AUTHENTICATED_API_REQUEST } from '../auth/auth-http-context';
import { AuthService } from '../auth/auth.service';
import { API_BASE_URL } from '../config/api.config';
import type {
  RecommendationItem,
  RecommendationsResponse,
  UpdatePreferencesRequest,
  UseCase,
  UserPreferences,
} from '../models/recommendation';

@Injectable({ providedIn: 'root' })
export class RecommendationService {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly apiBase = API_BASE_URL.replace(/\/$/, '');
  private readonly authContext = new HttpContext().set(AUTHENTICATED_API_REQUEST, true);

  private activeUserId: string | null = null;
  private prefGeneration = 0;
  private recGeneration = 0;

  readonly preferences = signal<UserPreferences | null>(null);
  readonly preferencesLoading = signal(false);
  readonly preferencesError = signal(false);

  readonly recommendations = signal<RecommendationItem[]>([]);
  readonly recommendationsConfigured = signal(false);
  readonly recommendationsLoading = signal(false);
  readonly recommendationsError = signal(false);

  readonly needsOnboarding = computed(() => {
    if (!this.readIsAuthenticated()) return false;
    const pref = this.preferences();
    return (
      pref !== null &&
      !pref.onboardingCompleted &&
      !pref.onboardingSkipped &&
      !pref.hasConfiguredInterests
    );
  });

  constructor() {
    effect(() => {
      const isAuthenticated = this.readIsAuthenticated();
      const userId = this.readCurrentUserId();

      if (!isAuthenticated || !userId) {
        if (this.activeUserId !== null) {
          this.prefGeneration++;
          this.recGeneration++;
          this.activeUserId = null;
          this.preferences.set(null);
          this.preferencesLoading.set(false);
          this.preferencesError.set(false);
          this.recommendations.set([]);
          this.recommendationsConfigured.set(false);
          this.recommendationsLoading.set(false);
          this.recommendationsError.set(false);
        }
        return;
      }

      if (this.activeUserId !== userId) {
        this.activeUserId = userId;
        this.preferences.set(null);
        this.preferencesError.set(false);
        this.recommendations.set([]);
        this.recommendationsConfigured.set(false);
        this.recommendationsError.set(false);
        void this.loadPreferences();
      }
    });
  }

  getUseCases(): Observable<UseCase[]> {
    return this.http.get<UseCase[]>(`${this.apiBase}/use-cases`);
  }

  async loadPreferences(): Promise<void> {
    const userId = this.activeUserId;
    if (!this.readIsAuthenticated() || !userId) return;

    const generation = ++this.prefGeneration;
    this.preferencesLoading.set(true);
    this.preferencesError.set(false);
    try {
      const pref = await firstValueFrom(
        this.http.get<UserPreferences>(`${this.apiBase}/preferences`, {
          context: this.authContext,
        }),
      );
      if (this.prefGeneration !== generation || this.activeUserId !== userId) return;
      this.preferences.set(pref);
      this.preferencesError.set(false);
    } catch {
      if (this.prefGeneration !== generation || this.activeUserId !== userId) return;
      this.preferencesError.set(true);
    } finally {
      if (this.prefGeneration === generation && this.activeUserId === userId) {
        this.preferencesLoading.set(false);
      }
    }
  }

  async savePreferences(request: UpdatePreferencesRequest): Promise<UserPreferences> {
    const userId = this.activeUserId;
    const saved = await firstValueFrom(
      this.http.put<UserPreferences>(`${this.apiBase}/preferences`, request, {
        context: this.authContext,
      }),
    );
    if (this.activeUserId === userId) {
      this.preferences.set(saved);
      void this.loadRecommendations();
    }
    return saved;
  }

  async skipOnboarding(): Promise<UserPreferences> {
    const userId = this.activeUserId;
    const saved = await firstValueFrom(
      this.http.post<UserPreferences>(
        `${this.apiBase}/preferences/skip-onboarding`,
        {},
        { context: this.authContext },
      ),
    );
    if (this.activeUserId === userId) {
      this.preferences.set(saved);
    }
    return saved;
  }

  async updateBrowsingHistorySetting(enabled: boolean): Promise<UserPreferences> {
    const userId = this.activeUserId;
    const saved = await firstValueFrom(
      this.http.put<UserPreferences>(
        `${this.apiBase}/preferences/browsing-history`,
        { enabled },
        { context: this.authContext },
      ),
    );
    if (this.activeUserId === userId) {
      this.preferences.set(saved);
      if (saved.hasConfiguredInterests) {
        void this.loadRecommendations();
      }
    }
    return saved;
  }

  async clearBrowsingHistory(): Promise<void> {
    const userId = this.activeUserId;
    await firstValueFrom(
      this.http.delete<void>(`${this.apiBase}/preferences/browsing-history`, {
        context: this.authContext,
      }),
    );
    if (this.activeUserId === userId && this.preferences()?.hasConfiguredInterests) {
      void this.loadRecommendations();
    }
  }

  async loadRecommendations(): Promise<void> {
    const userId = this.activeUserId;
    if (!this.readIsAuthenticated() || !userId) return;

    const generation = ++this.recGeneration;
    this.recommendationsLoading.set(true);
    this.recommendationsError.set(false);
    try {
      const response = await firstValueFrom(
        this.http.get<RecommendationsResponse>(`${this.apiBase}/recommendations`, {
          context: this.authContext,
        }),
      );
      if (this.recGeneration !== generation || this.activeUserId !== userId) return;
      this.recommendationsConfigured.set(response.configured);
      this.recommendations.set(response.items);
      this.recommendationsError.set(false);
    } catch {
      if (this.recGeneration !== generation || this.activeUserId !== userId) return;
      this.recommendationsError.set(true);
    } finally {
      if (this.recGeneration === generation && this.activeUserId === userId) {
        this.recommendationsLoading.set(false);
      }
    }
  }

  recordToolView(toolSlug: string): void {
    const normalized = toolSlug?.trim();
    if (!normalized) return;
    if (!this.readIsAuthenticated() || !this.preferences()?.browsingHistoryEnabled) {
      return;
    }

    void firstValueFrom(
      this.http.post<void>(
        `${this.apiBase}/recommendations/history/${encodeURIComponent(normalized)}`,
        {},
        { context: this.authContext },
      ),
    ).catch(() => {
      // Non-critical telemetry/history ping; ignore transient errors.
    });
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
}
