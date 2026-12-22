import type { Category } from './category';

export interface ToolListItem {
  id: number;
  name: string;
  slug: string;
  shortDescription: string;
  officialUrl: string;
  logoUrl: string | null;
  category: Category | null;
  createdAt: string;
}
