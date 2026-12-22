import { Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { forkJoin, Observable, of } from 'rxjs';
import { switchMap } from 'rxjs/operators';
import { AdminAiToolService } from '../../services/admin-ai-tool.service';
import type { AdminAiTool, AdminToolQuery } from '../../models/admin-ai-tool';
import type { PagedResponse } from '../../models/paged-response';

type ReviewQueue = 'verification' | 'approval';
type ReviewAction = 'verify' | 'rejectVerification' | 'reopenVerification' | 'approve' | 'rejectApproval' | 'reopenApproval';

@Component({
  selector: 'app-admin-review',
  imports: [RouterLink],
  templateUrl: './admin-review.html',
  styleUrl: './admin-review.scss',
})
export class AdminReview {
  private readonly api = inject(AdminAiToolService);
  readonly queue = signal<ReviewQueue>('verification');
  readonly tools = signal<AdminAiTool[]>([]);
  readonly loading = signal(false);
  readonly busyToolId = signal<number | null>(null);
  readonly error = signal<string | null>(null);
  readonly notice = signal<string | null>(null);

  constructor() { this.load(); }

  selectQueue(queue: ReviewQueue): void {
    if (this.queue() === queue) return;
    this.queue.set(queue);
    this.load();
  }

  load(): void {
    this.loading.set(true);
    this.error.set(null);
    const queries = this.queue() === 'verification'
      ? [this.query('Pending'), this.query('Rejected')]
      : [this.query('Verified', 'Pending'), this.query('Verified', 'Rejected')];
    forkJoin(queries.map((query) => this.allPages(query))).subscribe({
      next: (groups) => {
        const unique = new Map<number, AdminAiTool>();
        for (const tool of groups.flat()) unique.set(tool.id, tool);
        this.tools.set([...unique.values()]);
        this.loading.set(false);
      },
      error: () => { this.error.set('The review queue could not be loaded.'); this.loading.set(false); },
    });
  }

  runAction(tool: AdminAiTool, action: ReviewAction): void {
    if (this.busyToolId() !== null) return;
    this.busyToolId.set(tool.id);
    this.error.set(null);
    this.notice.set(null);
    this.api[action](tool.id).subscribe({
      next: () => {
        this.busyToolId.set(null);
        this.notice.set(this.actionMessage(action));
        this.load();
      },
      error: (response: { error?: { detail?: string; title?: string } }) => {
        this.busyToolId.set(null);
        this.error.set(response.error?.detail ?? response.error?.title ?? 'The review action could not be completed.');
      },
    });
  }

  private query(verificationStatus: string, approvalStatus = ''): AdminToolQuery {
    return { page: 1, pageSize: 100, search: '', verificationStatus, approvalStatus, isPublished: '' };
  }

  private allPages(query: AdminToolQuery, page = 1, collected: AdminAiTool[] = []): Observable<AdminAiTool[]> {
    return this.api.list({ ...query, page }).pipe(switchMap((response: PagedResponse<AdminAiTool>) => {
      const next = [...collected, ...response.items];
      return page < response.totalPages ? this.allPages(query, page + 1, next) : of(next);
    }));
  }

  private actionMessage(action: ReviewAction): string {
    return ({
      verify: 'Tool verified.', rejectVerification: 'Verification rejected; approval reset and publication cleared.',
      reopenVerification: 'Verification reopened.', approve: 'Tool approved; it remains unpublished.',
      rejectApproval: 'Approval rejected.', reopenApproval: 'Approval reopened.',
    } satisfies Record<ReviewAction, string>)[action];
  }
}
