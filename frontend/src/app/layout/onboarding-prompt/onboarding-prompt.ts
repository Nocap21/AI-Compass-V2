import { Component, effect, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import type { Category } from '../../models/category';
import type { UseCase } from '../../models/recommendation';
import { CategoryService } from '../../services/category.service';
import { RecommendationService } from '../../services/recommendation.service';

@Component({
  selector: 'app-onboarding-prompt',
  styleUrl: './onboarding-prompt.scss',
  templateUrl: './onboarding-prompt.html',
})
export class OnboardingPrompt {
  readonly recommendationService = inject(RecommendationService);
  private readonly categoryService = inject(CategoryService);

  readonly categories = signal<Category[]>([]);
  readonly useCases = signal<UseCase[]>([]);
  readonly optionsLoading = signal(false);
  readonly optionsError = signal(false);
  private optionsLoaded = false;

  readonly selectedCategoryIds = signal<number[]>([]);
  readonly selectedUseCaseIds = signal<number[]>([]);
  readonly saving = signal(false);
  readonly skipping = signal(false);
  readonly errorMessage = signal<string | null>(null);

  constructor() {
    effect(() => {
      if (this.recommendationService.needsOnboarding() && !this.optionsLoaded && !this.optionsLoading()) {
        void this.loadOptions();
      }
    });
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
      this.optionsLoaded = true;
    } catch {
      this.optionsError.set(true);
    } finally {
      this.optionsLoading.set(false);
    }
  }

  toggleCategory(id: number): void {
    this.errorMessage.set(null);
    this.selectedCategoryIds.update((ids) =>
      ids.includes(id) ? ids.filter((item) => item !== id) : [...ids, id],
    );
  }

  toggleUseCase(id: number): void {
    this.errorMessage.set(null);
    this.selectedUseCaseIds.update((ids) =>
      ids.includes(id) ? ids.filter((item) => item !== id) : [...ids, id],
    );
  }

  hasSelection(): boolean {
    return this.selectedCategoryIds().length > 0 || this.selectedUseCaseIds().length > 0;
  }

  async save(): Promise<void> {
    if (!this.hasSelection()) {
      this.errorMessage.set('Select at least one category or use case to continue.');
      return;
    }

    this.saving.set(true);
    this.errorMessage.set(null);
    try {
      await this.recommendationService.savePreferences({
        categoryIds: this.selectedCategoryIds(),
        useCaseIds: this.selectedUseCaseIds(),
      });
    } catch {
      this.errorMessage.set('Could not save your preferences. Please try again.');
    } finally {
      this.saving.set(false);
    }
  }

  async skip(): Promise<void> {
    this.skipping.set(true);
    this.errorMessage.set(null);
    try {
      await this.recommendationService.skipOnboarding();
    } catch {
      this.errorMessage.set('Could not skip onboarding right now. Please try again.');
    } finally {
      this.skipping.set(false);
    }
  }
}
