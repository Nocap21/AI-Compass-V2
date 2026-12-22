import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';
import type { AdminAiTool, AdminToolQuery } from '../../models/admin-ai-tool';
import type { PagedResponse } from '../../models/paged-response';
import { AdminAiToolService } from '../../services/admin-ai-tool.service';
import { AdminReview } from './admin-review';

describe('AdminReview', () => {
  let fixture: ComponentFixture<AdminReview>;
  let api: Record<string, ReturnType<typeof vi.fn>>;
  const makeTool = (id: number, verificationStatus: AdminAiTool['verificationStatus'], approvalStatus: AdminAiTool['approvalStatus']): AdminAiTool => ({
    id, name: `Tool ${id}`, slug: `tool-${id}`, shortDescription: 'Review this tool', description: null,
    officialUrl: 'https://tool.example', logoUrl: null, category: { id: 2, name: 'Category', slug: 'category', description: null },
    verificationStatus, approvalStatus, isPublished: false, createdAt: '2026-01-01T00:00:00Z', updatedAt: null,
    acquisitionMethod: 'Manual', externalReferenceId: 'ext-1', sourceUrl: 'https://source.example/item',
    source: { id: 3, name: 'Directory', sourceType: 'Directory', baseUrl: 'https://source.example' },
    publishedAt: null,
  });
  const pending = makeTool(1, 'Pending', 'Pending');
  const verificationRejected = makeTool(2, 'Rejected', 'Pending');
  const approvalPending = makeTool(3, 'Verified', 'Pending');
  const approvalRejected = makeTool(4, 'Verified', 'Rejected');

  beforeEach(async () => {
    api = {
      list: vi.fn((query: AdminToolQuery) => {
        const result = query.verificationStatus === 'Pending' ? [pending]
          : query.verificationStatus === 'Rejected' ? [verificationRejected]
            : query.approvalStatus === 'Pending' ? [approvalPending] : [approvalRejected];
        return of({ items: result, page: 1, pageSize: 100, totalCount: result.length, totalPages: 1 });
      }),
      verify: vi.fn(() => of(pending)), rejectVerification: vi.fn(() => of(verificationRejected)),
      reopenVerification: vi.fn(() => of(verificationRejected)), approve: vi.fn(() => of(approvalPending)),
      rejectApproval: vi.fn(() => of(approvalRejected)), reopenApproval: vi.fn(() => of(approvalRejected)),
    };
    await TestBed.configureTestingModule({
      imports: [AdminReview], providers: [provideRouter([]), { provide: AdminAiToolService, useValue: api }],
    }).compileComponents();
    fixture = TestBed.createComponent(AdminReview);
    fixture.detectChanges();
  });

  it('renders verification queue metadata and only valid actions for pending and rejected records', () => {
    const content = fixture.nativeElement.textContent;
    expect(content).toContain('Tool 1');
    expect(content).toContain('Directory');
    expect(content).toContain('ext-1');
    expect(fixture.nativeElement.textContent).toContain('Verify');
    expect(fixture.nativeElement.textContent).toContain('Reject verification');
    expect(fixture.nativeElement.textContent).toContain('Reopen verification');
    const buttons = [...fixture.nativeElement.querySelectorAll('button')].map((button: HTMLButtonElement) => button.textContent ?? '');
    expect(buttons.some((text) => /publish/i.test(text))).toBe(false);
  });

  it('shows approval actions only for verified pending or rejected records', () => {
    fixture.componentInstance.selectQueue('approval');
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Approve');
    expect(fixture.nativeElement.textContent).toContain('Reject approval');
    expect(fixture.nativeElement.textContent).toContain('Reopen approval');
    expect(api['list']).toHaveBeenCalledWith(expect.objectContaining({ verificationStatus: 'Verified', approvalStatus: 'Pending' }));
  });

  it('blocks duplicate actions while saving, then reports success and refreshes queues', () => {
    const subject = new Subject<AdminAiTool>();
    api['verify'].mockReturnValue(subject);
    fixture.componentInstance.runAction(pending, 'verify');
    fixture.componentInstance.runAction(pending, 'verify');
    expect(api['verify']).toHaveBeenCalledTimes(1);
    expect(fixture.componentInstance.busyToolId()).toBe(pending.id);
    subject.next(pending);
    subject.complete();
    expect(fixture.componentInstance.busyToolId()).toBeNull();
    expect(fixture.componentInstance.notice()).toBe('Tool verified.');
    expect(api['list']).toHaveBeenCalledTimes(4);
  });

  it('shows empty and error states with a retry path', () => {
    const pendingLoad = new Subject<PagedResponse<AdminAiTool>>();
    api['list'].mockReturnValue(pendingLoad);
    fixture.componentInstance.load();
    expect(fixture.componentInstance.loading()).toBe(true);
    pendingLoad.next({ items: [], page: 1, pageSize: 100, totalCount: 0, totalPages: 0 });
    pendingLoad.complete();
    expect(fixture.componentInstance.loading()).toBe(false);

    api['list'].mockReturnValue(of({ items: [], page: 1, pageSize: 100, totalCount: 0, totalPages: 0 }));
    fixture.componentInstance.load();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('No tools are waiting');
    api['list'].mockReturnValueOnce(throwError(() => new Error('offline')));
    fixture.componentInstance.load();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[role="alert"]')).not.toBeNull();
    expect(fixture.nativeElement.textContent).toContain('Retry');
  });
});
