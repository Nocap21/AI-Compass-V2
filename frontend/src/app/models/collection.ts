import type { Category } from './category';

export interface CollectionUpsertRequest {
  name: string;
  description: string | null;
}

export interface CollectionSummary {
  id: number;
  name: string;
  description: string | null;
  itemCount: number;
  toolSlugs: string[];
  createdAt: string;
  updatedAt: string;
}

export interface CollectionToolItem {
  id: number;
  name: string;
  slug: string;
  shortDescription: string;
  officialUrl: string;
  logoUrl: string | null;
  category: Category | null;
  createdAt: string;
  addedAt: string;
}

export interface CollectionDetail {
  id: number;
  name: string;
  description: string | null;
  itemCount: number;
  createdAt: string;
  updatedAt: string;
  items: CollectionToolItem[];
}
