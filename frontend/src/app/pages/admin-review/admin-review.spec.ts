import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';
import type { AdminAiTool, AdminAiToolDetail, AdminToolQuery } from '../../models/admin-ai-tool';
import type { PagedResponse } from '../../models/paged-response';
import { AdminAcquisitionService } from '../../services/admin-acquisition.service';
import { AdminAiToolService } from '../../services/admin-ai-tool.service';
import { CategoryService } from '../../services/category.service';
import { AdminReview } from './admin-review';

describe('AdminReview', () => {
  let fixture: ComponentFixture<AdminReview>;
  let api: Record<string, ReturnType<typeof vi.fn>>;

  const makeTool = (
    id: number,
    verificationStatus: AdminAiTool['verificationStatus'],
    approvalStatus: AdminAiTool['approvalStatus']
  ): AdminAiTool => ({
    id,
    name: `Tool ${id}`,
    slug: `tool-${id}`,
    shortDescription: 'Review this tool',
    description: 'Detailed tool description',
    officialUrl: 'https://tool.example',
    logoUrl: null,
    category: { id: 2, name: 'Category', slug: 'category', description: null },
    verificationStatus,
    approvalStatus,
    isPublished: false,
    createdAt: '2026-01-01T00:00:00Z',
    updatedAt: null,
    acquisitionMethod: 'AutomatedDiscovery',
    externalReferenceId: 'ext-1',
    sourceUrl: 'https://source.example/item',
    source: { id: 3, name: 'Directory', sourceType: 'Rss', baseUrl: 'https://source.example' },
    publishedAt: null,
  });

  const pending = makeTool(1, 'Pending', 'Pending');
  const approvalPending = makeTool(3, 'Verified', 'Pending');
  const detail: AdminAiToolDetail = {
    ...pending,
    normalizedOfficialUrl: 'https://tool.example',
    acquisitionProvenance: {
      jobId: 'job-999',
      rawUrl: 'https://tool.example?utm_source=rss',
      processedAt: '2026-01-01T00:05:00Z',
      message: 'Candidate saved as pending review.',
    },
  };

  beforeEach(async () => {
    api = {
      list: vi.fn((query: AdminToolQuery) => {
        const items = query.verificationStatus === 'Verified' ? [approvalPending] : [pending];
        return of({ items, page: query.page, pageSize: query.pageSize, totalCount: items.length, totalPages: 1 });
      }),
      get: vi.fn(() => of(detail)),
      update: vi.fn(() => of(pending)),
      verify: vi.fn(() => of(pending)),
      rejectVerification: vi.fn(() => of(pending)),
      reopenVerification: vi.fn(() => of(pending)),
      approve: vi.fn(() => of(approvalPending)),
      rejectApproval: vi.fn(() => of(approvalPending)),
      reopenApproval: vi.fn(() => of(approvalPending)),
    };

    await TestBed.configureTestingModule({
      imports: [AdminReview],
      providers: [
        provideRouter([]),
        { provide: AdminAiToolService, useValue: api },
        { provide: AdminAcquisitionService, useValue: { getSources: () => of([]) } },
        { provide: CategoryService, useValue: { getCategories: () => of([{ id: 2, name: 'Category', slug: 'category', description: null }]) } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(AdminReview);
    fixture.detectChanges();
  });

  it('uses server-side pagination, renders verification metadata, and excludes publish buttons', () => {
    expect(api['list']).toHaveBeenCalledWith(expect.objectContaining({
      page: 1,
      pageSize: 20,
      verificationStatus: 'Pending',
      sortBy: 'createdAt',
      sortDirection: 'desc',
    }));
    const content = fixture.nativeElement.textContent;
    expect(content).toContain('Tool 1');
    expect(content).toContain('Directory');
    expect(content).toContain('ext-1');
    expect(content).toContain('Verify');
    expect(content).toContain('Reject verification');
    const buttons = [...fixture.nativeElement.querySelectorAll('button')].map((b: HTMLButtonElement) => b.textContent ?? '');
    expect(buttons.some((text) => /publish/i.test(text))).toBe(false);
  });

  it('loads candidate provenance and supports inline metadata editing without changing lifecycle', () => {
    fixture.componentInstance.inspectTool(1);
    fixture.detectChanges();
    expect(api['get']).toHaveBeenCalledWith(1);
    expect(fixture.nativeElement.textContent).toContain('job-999');
    expect(fixture.nativeElement.textContent).toContain('Candidate saved as pending review.');

    fixture.componentInstance.startEdit(detail);
    fixture.componentInstance.editForm.controls.name.setValue('Updated Tool 1');
    fixture.componentInstance.saveEdit();
    expect(api['update']).toHaveBeenCalledWith(1, expect.objectContaining({ name: 'Updated Tool 1' }));
    expect(fixture.componentInstance.notice()).toContain('Lifecycle status was preserved');
  });

  it('switches to approval queue and queries verified pending candidates', () => {
    fixture.componentInstance.selectQueue('approval');
    fixture.detectChanges();
    expect(api['list']).toHaveBeenLastCalledWith(expect.objectContaining({
      verificationStatus: 'Verified',
      approvalStatus: 'Pending',
    }));
    expect(fixture.nativeElement.textContent).toContain('Approve');
  });

  it('blocks duplicate actions while saving and handles empty/error states', () => {
    const subject = new Subject<AdminAiTool>();
    api['verify'].mockReturnValue(subject);
    fixture.componentInstance.runAction(pending, 'verify');
    fixture.componentInstance.runAction(pending, 'verify');
    expect(api['verify']).toHaveBeenCalledTimes(1);
    subject.next(pending);
    subject.complete();
    expect(fixture.componentInstance.notice()).toBe('Tool verified.');

    api['list'].mockReturnValueOnce(of({ items: [], page: 1, pageSize: 20, totalCount: 0, totalPages: 0 } satisfies PagedResponse<AdminAiTool>));
    fixture.componentInstance.load();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('No tools are waiting');

    api['list'].mockReturnValueOnce(throwError(() => new Error('offline')));
    fixture.componentInstance.load();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[role="alert"]')).not.toBeNull();
  });

  it('debounces search input and cleans up subscriptions on destroy', () => {
    vi.useFakeTimers();
    try {
      const initialCalls = api['list'].mock.calls.length;
      fixture.componentInstance.updateTextFilter('search', 'a');
      fixture.componentInstance.updateTextFilter('search', 'ai');
      expect(api['list'].mock.calls.length).toBe(initialCalls);

      vi.advanceTimersByTime(300);
      expect(api['list'].mock.calls.length).toBe(initialCalls + 1);
      expect(api['list']).toHaveBeenLastCalledWith(expect.objectContaining({ search: 'ai', page: 1 }));

      fixture.componentInstance.updateTextFilter('search', 'after-destroy');
      fixture.destroy();
      vi.advanceTimersByTime(300);
      expect(api['list'].mock.calls.length).toBe(initialCalls + 1);
    } finally {
      vi.useRealTimers();
    }
  });
});
