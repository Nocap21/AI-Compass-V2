export interface AdminAiTool {
  id: number;
  name: string;
  slug: string;
  shortDescription: string;
  description: string | null;
  officialUrl: string;
  logoUrl: string | null;
  category: { id: number; name: string; slug: string; description: string | null } | null;
  verificationStatus: 'Pending' | 'Verified' | 'Rejected';
  approvalStatus: 'Pending' | 'Approved' | 'Rejected';
  isPublished: boolean;
  createdAt: string;
  updatedAt: string | null;
  acquisitionMethod: string;
  externalReferenceId: string | null;
  sourceUrl: string | null;
  source: { id: number; name: string; sourceType: string; baseUrl: string } | null;
  publishedAt: string | null;
}

export interface AdminAiToolRequest {
  name: string;
  shortDescription: string;
  description: string | null;
  officialUrl: string;
  logoUrl: string | null;
  categoryId: number | null;
}

export interface AdminToolQuery {
  page: number;
  pageSize: number;
  search: string;
  verificationStatus: string;
  approvalStatus: string;
  isPublished: string;
}
