export type AcquisitionSourceType = 'Rss' | 'Sitemap' | 'GitHubDataset';

export interface AdminAcquisitionSource {
  id: number;
  name: string;
  sourceType: string;
  baseUrl: string;
  isActive: boolean;
  isScheduled: boolean;
  scheduleIntervalMinutes: number | null;
  nextRunAt: string | null;
  adapterKey: string | null;
  configurationJson: string | null;
  createdAt: string;
  lastCheckedAt: string | null;
  lastSuccessAt: string | null;
  consecutiveFailures: number;
  lastErrorSummary: string | null;
}

export interface AdminAcquisitionSourceRequest {
  name: string;
  sourceType: AcquisitionSourceType;
  baseUrl: string;
  isActive: boolean;
  isScheduled: boolean;
  scheduleIntervalMinutes: number | null;
  adapterKey: string | null;
  configurationJson: string | null;
}

export interface AdminBulkUrlSubmitRequest {
  urls: string[];
}

export interface AdminAcquisitionJobQuery {
  page: number;
  pageSize: number;
  status?: string;
  jobType?: string;
  sourceId?: number | null;
}

export interface AdminAcquisitionJob {
  id: string;
  sourceId: number | null;
  sourceName: string | null;
  jobType: string;
  triggerType: string;
  status: string;
  attemptCount: number;
  discoveredCount: number;
  processedCount: number;
  createdCount: number;
  duplicateCount: number;
  invalidCount: number;
  failedCount: number;
  cancellationRequested: boolean;
  createdAt: string;
  startedAt: string | null;
  completedAt: string | null;
  lastErrorSummary: string | null;
}

export interface AdminAcquisitionJobItem {
  id: number;
  rawUrl: string;
  normalizedUrl: string | null;
  externalReferenceId: string | null;
  outcome: string;
  aiToolId: number | null;
  httpStatusCode: number | null;
  errorCode: string | null;
  message: string | null;
  createdAt: string;
  processedAt: string | null;
}

export interface AdminAcquisitionJobDetail {
  job: AdminAcquisitionJob;
  items: AdminAcquisitionJobItem[];
  totalItemCount?: number;
  itemsTruncated?: boolean;
}
