import type { Category } from './category';

export interface ToolMatchRequest {
  query: string;
}

export interface MatchedAiTool {
  id: number;
  name: string;
  slug: string;
  shortDescription: string;
  officialUrl: string;
  logoUrl: string | null;
  category: Category | null;
  matchedUseCases: string[];
  matchReasons: string[];
}

export interface ToolMatchResponse {
  query: string;
  items: MatchedAiTool[];
}
