export type ToolSortBy = 'name' | 'createdAt';
export type SortDirection = 'asc' | 'desc';

export interface ToolListQuery {
  page?: number;
  pageSize?: number;
  search?: string;
  categoryId?: number | null;
  sortBy?: ToolSortBy;
  sortDirection?: SortDirection;
}
