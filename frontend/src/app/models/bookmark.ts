import type { Category } from './category';

export interface BookmarkItem {
  id: number;
  name: string;
  slug: string;
  shortDescription: string;
  officialUrl: string;
  logoUrl: string | null;
  category: Category | null;
  createdAt: string;
  bookmarkedAt: string;
}

export interface BookmarkStatusResponse {
  toolSlug: string;
  isBookmarked: boolean;
  bookmarkedAt: string | null;
}

export interface BookmarkImportRequest {
  slugs: string[];
}

export interface BookmarkImportResponse {
  importedCount: number;
  alreadyBookmarkedCount: number;
  ignoredSlugs: string[];
  bookmarks: BookmarkItem[];
}
