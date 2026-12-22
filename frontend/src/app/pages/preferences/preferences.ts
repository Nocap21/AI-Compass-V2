import { Component, effect, inject, OnInit, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import type { Category } from '../../models/category';
import type { UseCase } from '../../models/recommendation';
import { CategoryService } from '../../services/category.service';
import { RecommendationService } from '../../services/recommendation.service';

@Component({
  imports: [RouterLink],
  selector: 'app-preferences',
  styleUrl: './preferences.scss',
  templateUrl: './preferences.html',
})
export class Preferences implements OnInit {
  readonly recommendationService = inject(RecommendationService);
  private readonly categoryService = inject(CategoryService);

  readonly categories = signal<Category[]>([]);
  readonly useCases = signal<UseCase[]>([]);
  readonly optionsLoading = signal(true);
  readonly optionsError = signal(false);

  readonly selectedCategoryIds = signal<number[]>([]);
  readonly selectedUseCaseIds = signal<number[]>([]);
  readonly saving = signal(false);
  readonly saveSuccess = signal<string | null>(null);
  readonly saveError = signal<string | null>(null);

  readonly updatingHistory = signal(false);
  readonly confirmingClearHistory = signal(false);
  readonly clearingHistory = signal(false);
  readonly historyMessage = signal<string | null>(null);
  readonly historyError = signal<string | null>(null);

  constructor() {
    effect(() => {
      const pref = this.recommendationService.preferences();
      if (pref) {
        this.selectedCategoryIds.set([...pref.categoryIds]);
        this.selectedUseCaseIds.set([...pref.useCaseIds]);
      }
    });
  }

  ngOnInit(): void {
    void this.loadOptions();
  }

  async loadOptions(): Promise<void> {
    this.optionsLoading.set(true);
    this.optionsError.set(false);
    try {
      const [categories, useCases] = await Promise.all([
        firstValueFrom(this.categoryService.getCategories()),
        firstValueFrom(this.recommendationService.getUseCases()),
      ]);
      this.categories.set(categories);
      this.useCases.set(useCases);
    } catch {
      this.optionsError.set(true);
    } finally {
      this.optionsLoading.set(false);
    }
  }

  toggleCategory(id: number): void {
    this.saveSuccess.set(null);
    this.saveError.set(null);
    this.selectedCategoryIds.update((ids) =>
      ids.includes(id) ? ids.filter((item) => item !== id) : [...ids, id],
    );
  }

  toggleUseCase(id: number): void {
    this.saveSuccess.set(null);
    this.saveError.set(null);
    this.selectedUseCaseIds.update((ids) =>
      ids.includes(id) ? ids.filter((item) => item !== id) : [...ids, id],
    );
  }

  hasSelection(): boolean {
    return this.selectedCategoryIds().length > 0 || this.selectedUseCaseIds().length > 0;
  }

  async savePreferences(): Promise<void> {
    this.saveSuccess.set(null);
    this.saveError.set(null);
    if (!this.hasSelection()) {
      this.saveError.set('Select at least one category or use-case interest.');
      return;
    }

    this.saving.set(true);
    try {
      await this.recommendationService.savePreferences({
        categoryIds: this.selectedCategoryIds(),
        useCaseIds: this.selectedUseCaseIds(),
      });
      this.saveSuccess.set('Preferences saved. Your homepage recommendations will reflect these interests.');
    } catch {
      this.saveError.set('Could not save preferences. Please try again.');
    } finally {
      this.saving.set(false);
    }
  }

  async toggleBrowsingHistory(): Promise<void> {
    const current = this.recommendationService.preferences()?.browsingHistoryEnabled ?? false;
    this.updatingHistory.set(true);
    this.historyMessage.set(null);
    this.historyError.set(null);
    try {
      const updated = await this.recommendationService.updateBrowsingHistorySetting(!current);
      this.historyMessage.set(
        updated.browsingHistoryEnabled
          ? 'Browsing-history personalization is now enabled.'
          : 'Browsing-history personalization is now disabled.',
      );
    } catch {
      this.historyError.set('Could not update browsing-history setting. Please try again.');
    } finally {
      this.updatingHistory.set(false);
    }
  }

  requestClearHistory(): void {
    this.confirmingClearHistory.set(true);
    this.historyMessage.set(null);
    this.historyError.set(null);
  }

  cancelClearHistory(): void {
    this.confirmingClearHistory.set(false);
  }

  async confirmClearHistory(): Promise<void> {
    this.clearingHistory.set(true);
    this.historyMessage.set(null);
    this.historyError.set(null);
    try {
      await this.recommendationService.clearBrowsingHistory();
      this.confirmingClearHistory.set(false);
      this.historyMessage.set('Your browsing history has been cleared. Bookmarks and saved interests were not affected.');
    } catch {
      this.historyError.set('Could not clear browsing history. Please try again.');
    } finally {
      this.clearingHistory.set(false);
    }
  }
}
