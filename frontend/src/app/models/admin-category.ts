export interface AdminCategory {
  id: number;
  name: string;
  slug: string;
  description: string | null;
  isActive: boolean;
  toolCount: number;
  createdAt: string;
  updatedAt: string | null;
}

export interface AdminCategoryRequest {
  name: string;
  description: string | null;
}
