import type { Category } from './category';

export interface UseCase {
  id: number;
  name: string;
  slug: string;
  description: string | null;
}

export interface UserPreferences {
  onboardingCompleted: boolean;
  onboardingSkipped: boolean;
  hasConfiguredInterests: boolean;
  browsingHistoryEnabled: boolean;
  categoryIds: number[];
  useCaseIds: number[];
  updatedAt: string | null;
}

export interface UpdatePreferencesRequest {
  categoryIds: number[];
  useCaseIds: number[];
  browsingHistoryEnabled?: boolean;
}

export interface RecommendationItem {
  id: number;
  name: string;
  slug: string;
  shortDescription: string;
  officialUrl: string;
  logoUrl: string | null;
  category: Category | null;
  score: number;
}

export interface RecommendationsResponse {
  configured: boolean;
  items: RecommendationItem[];
}
