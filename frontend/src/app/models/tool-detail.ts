import type { Category } from './category';

export interface ToolDetail {
  id: number;
  name: string;
  slug: string;
  shortDescription: string;
  description: string | null;
  officialUrl: string;
  logoUrl: string | null;
  category: Category | null;
}
