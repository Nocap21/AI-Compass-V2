import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';
import type { AdminAiTool, AdminToolQuery } from '../../models/admin-ai-tool';
import type { PagedResponse } from '../../models/paged-response';
import { AdminAiToolService } from '../../services/admin-ai-tool.service';
import { AdminPublication } from './admin-publication';

describe('AdminPublication', () => {
  let fixture: ComponentFixture<AdminPublication>;
  let api: { list: ReturnType<typeof vi.fn>; publish: ReturnType<typeof vi.fn>; unpublish: ReturnType<typeof vi.fn> };
  const makeTool = (id: number, verificationStatus: AdminAiTool['verificationStatus'], approvalStatus: AdminAiTool['approvalStatus'], isPublished = false): AdminAiTool => ({
    id, name: `Publication tool ${id}`, slug: `publication-tool-${id}`, shortDescription: 'Tool summary', description: null,
    officialUrl: 'https://tool.example', logoUrl: null, category: { id: 1, name: 'Writing', slug: 'writing', description: null },
    verificationStatus, approvalStatus, isPublished, createdAt: '2026-01-01T00:00:00Z', updatedAt: null,
    acquisitionMethod: 'Manual', externalReferenceId: null, sourceUrl: null, source: null,
    publishedAt: isPublished ? '2026-03-01T12:30:00Z' : null,
  });
  const ready = makeTool(1, 'Verified', 'Approved');
  const published = makeTool(2, 'Verified', 'Approved', true);
  const pending = makeTool(3, 'Pending', 'Approved');
  const rejected = makeTool(4, 'Verified', 'Rejected');

  beforeEach(async () => {
    api = {
      list: vi.fn((_query: AdminToolQuery) => of({ items: [ready, published, pending, rejected], page: 1, pageSize: 100, totalCount: 4, totalPages: 1 })),
      publish: vi.fn(() => of(ready)), unpublish: vi.fn(() => of(published)),
    };
    await TestBed.configureTestingModule({ imports: [AdminPublication], providers: [provideRouter([]), { provide: AdminAiToolService, useValue: api }] }).compileComponents();
    fixture = TestBed.createComponent(AdminPublication);
    fixture.detectChanges();
  });

  it('shows the ready, published and not-eligible queues with valid controls and publication date', () => {
    expect(fixture.nativeElement.querySelector('#ready-heading').textContent).toContain('1');
    expect(fixture.nativeElement.querySelector('#published-heading').textContent).toContain('1');
    expect(fixture.nativeElement.querySelector('#not-eligible-heading').textContent).toContain('2');
    expect(fixture.nativeElement.textContent).toContain('Published Mar 1, 2026');
    const rows = [...fixture.nativeElement.querySelectorAll('.tool-row')] as HTMLElement[];
    expect(rows[0].textContent).toContain('Publish');
    expect(rows[1].textContent).toContain('Unpublish');
    expect(rows[2].textContent).toContain('Publication unavailable');
    expect(rows[2].querySelector('button')).toBeNull();
    expect(rows[3].querySelector('button')).toBeNull();
  });

  it('requires publish confirmation, sends no request on cancel, prevents duplicates and refreshes after success', () => {
    const pending = new Subject<AdminAiTool>();
    api.publish.mockReturnValue(pending);
    fixture.componentInstance.requestPublish(ready);
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('make this tool publicly visible through AI Compass');
    fixture.componentInstance.cancelConfirmation();
    expect(api.publish).not.toHaveBeenCalled();

    fixture.componentInstance.requestPublish(ready);
    fixture.componentInstance.confirmAction();
    fixture.componentInstance.confirmAction();
    expect(api.publish).toHaveBeenCalledTimes(1);
    expect(fixture.componentInstance.busyToolId()).toBe(ready.id);
    pending.next(ready);
    pending.complete();
    expect(fixture.componentInstance.confirmation()).toBeNull();
    expect(fixture.componentInstance.notice()).toContain('public discovery');
    expect(api.list).toHaveBeenCalledTimes(2);
  });

  it('requires unpublish confirmation and calls unpublish only after confirmation', () => {
    fixture.componentInstance.requestUnpublish(published);
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('remove this tool from public discovery');
    fixture.componentInstance.confirmAction();
    expect(api.unpublish).toHaveBeenCalledWith(published.id);
    expect(fixture.componentInstance.notice()).toContain('removed from public discovery');
  });

  it('supports debounced search and reports loading, empty, and failed-action states', () => {
    vi.useFakeTimers();
    try {
      const initialCalls = api.list.mock.calls.length;
      fixture.componentInstance.searchFor('v');
      fixture.componentInstance.searchFor('vo');
      fixture.componentInstance.searchFor('voice');
      expect(api.list.mock.calls.length).toBe(initialCalls);

      vi.advanceTimersByTime(300);
      expect(api.list.mock.calls.length).toBe(initialCalls + 1);
      expect(api.list).toHaveBeenLastCalledWith(expect.objectContaining({ search: 'voice' }));
    } finally {
      vi.useRealTimers();
    }
    const loading = new Subject<PagedResponse<AdminAiTool>>();
    api.list.mockReturnValueOnce(loading);
    fixture.componentInstance.load();
    expect(fixture.componentInstance.loading()).toBe(true);
    loading.next({ items: [], page: 1, pageSize: 100, totalCount: 0, totalPages: 0 });
    loading.complete();
    expect(fixture.componentInstance.loading()).toBe(false);
    api.list.mockReturnValue(of({ items: [], page: 1, pageSize: 100, totalCount: 0, totalPages: 0 }));
    fixture.componentInstance.load();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('No tools are ready to publish');

    api.publish.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 400, error: { detail: 'Denied' } })));
    fixture.componentInstance.requestPublish(ready);
    fixture.componentInstance.confirmAction();
    expect(fixture.componentInstance.actionError()).toBe('Denied');
    expect(fixture.componentInstance.notice()).toBeNull();
    expect(fixture.componentInstance.confirmation()).not.toBeNull();
  });

  it('traps focus in confirmation dialog, closes on Escape when idle, blocks Escape while saving, and restores focus', async () => {
    const trigger = fixture.nativeElement.querySelector('.queue button') as HTMLButtonElement;
    trigger.focus();

    fixture.componentInstance.requestPublish(ready);
    fixture.detectChanges();
    await Promise.resolve();
    fixture.detectChanges();

    const dialog = fixture.nativeElement.querySelector('[role="dialog"]') as HTMLElement;
    expect(dialog).not.toBeNull();
    expect(dialog.contains(document.activeElement)).toBe(true);

    const buttons = Array.from(dialog.querySelectorAll<HTMLButtonElement>('button:not([disabled])'));
    expect(buttons.length).toBe(2);

    buttons[1].focus();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Tab', bubbles: true }));
    expect(document.activeElement).toBe(buttons[0]);

    buttons[0].focus();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Tab', shiftKey: true, bubbles: true }));
    expect(document.activeElement).toBe(buttons[1]);

    // Block Escape while request is in flight
    fixture.componentInstance.busyToolId.set(ready.id);
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    expect(fixture.componentInstance.confirmation()).not.toBeNull();

    // Allow Escape when idle and restore focus
    fixture.componentInstance.busyToolId.set(null);
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    fixture.detectChanges();

    expect(fixture.componentInstance.confirmation()).toBeNull();
    expect(document.activeElement).toBe(trigger);
  });
});
