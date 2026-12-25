import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';
import type { AdminAiTool } from '../../models/admin-ai-tool';
import { AdminAcquisitionService } from '../../services/admin-acquisition.service';
import { CategoryService } from '../../services/category.service';
import { AdminAiToolService } from '../../services/admin-ai-tool.service';
import { AdminTools } from './admin-tools';

describe('AdminTools', () => {
  let fixture: ComponentFixture<AdminTools>;
  let api: { list: ReturnType<typeof vi.fn>; get: ReturnType<typeof vi.fn>; create: ReturnType<typeof vi.fn>; update: ReturnType<typeof vi.fn> };
  const tool: AdminAiTool = {
    id: 5, name: 'Voice Helper', slug: 'voice-helper', shortDescription: 'Speech assistant',
    description: null, officialUrl: 'https://voice.example', logoUrl: null,
    category: { id: 2, name: 'Audio', slug: 'audio', description: null },
    verificationStatus: 'Pending', approvalStatus: 'Pending', isPublished: false,
    createdAt: '2026-01-01T00:00:00Z', updatedAt: null,
    acquisitionMethod: 'Manual', externalReferenceId: null, sourceUrl: null, source: null,
    publishedAt: null,
  };

  beforeEach(async () => {
    api = {
      list: vi.fn(() => of({ items: [tool], page: 1, pageSize: 20, totalCount: 1, totalPages: 1 })),
      get: vi.fn(() => of(tool)), create: vi.fn(() => of(tool)), update: vi.fn(() => of(tool)),
    };
    await TestBed.configureTestingModule({
      imports: [AdminTools], providers: [provideRouter([]),
        { provide: AdminAiToolService, useValue: api },
        { provide: AdminAcquisitionService, useValue: { getSources: () => of([]) } },
        { provide: CategoryService, useValue: { getCategories: () => of([{ id: 2, name: 'Audio', slug: 'audio', description: null }]) } }],
    }).compileComponents();
    fixture = TestBed.createComponent(AdminTools);
    fixture.detectChanges();
  });

  it('renders lifecycle states and reloads using debounced search and status filters', () => {
    expect(fixture.nativeElement.textContent).toContain('Voice Helper');
    expect(fixture.nativeElement.textContent).toContain('Pending');

    vi.useFakeTimers();
    try {
      const initialCalls = api.list.mock.calls.length;
      fixture.componentInstance.updateFilter('search', 'v');
      fixture.componentInstance.updateFilter('search', 'vo');
      fixture.componentInstance.updateFilter('search', 'voice');
      expect(api.list.mock.calls.length).toBe(initialCalls);

      vi.advanceTimersByTime(300);
      expect(api.list.mock.calls.length).toBe(initialCalls + 1);
    } finally {
      vi.useRealTimers();
    }

    fixture.componentInstance.updateFilter('isPublished', 'false');
    fixture.componentInstance.updateFilter('acquisitionMethod', 'AutomatedDiscovery');
    expect(api.list).toHaveBeenLastCalledWith(expect.objectContaining({
      search: 'voice',
      isPublished: 'false',
      acquisitionMethod: 'AutomatedDiscovery',
    }));
  });

  it('ignores stale in-flight list responses when a newer request completes first', () => {
    const first = new Subject<{ items: AdminAiTool[]; page: number; pageSize: number; totalCount: number; totalPages: number }>();
    const second = new Subject<{ items: AdminAiTool[]; page: number; pageSize: number; totalCount: number; totalPages: number }>();
    api.list.mockReturnValueOnce(first).mockReturnValueOnce(second);

    fixture.componentInstance.updateFilter('isPublished', 'true');
    fixture.componentInstance.updateFilter('isPublished', 'false');

    const newerTool = { ...tool, id: 99, name: 'Newer Tool' };
    second.next({ items: [newerTool], page: 1, pageSize: 20, totalCount: 1, totalPages: 1 });
    second.complete();

    first.next({ items: [{ ...tool, id: 100, name: 'Stale Tool' }], page: 1, pageSize: 20, totalCount: 1, totalPages: 1 });
    first.complete();

    expect(fixture.componentInstance.tools().map((t) => t.name)).toEqual(['Newer Tool']);
  });

  it('validates create input, submits metadata, and loads existing values for edit', () => {
    const component = fixture.componentInstance;
    component.startCreate();
    component.submit();
    expect(api.create).not.toHaveBeenCalled();
    component.form.setValue({ name: 'My Tool', shortDescription: 'A description', description: '',
      officialUrl: 'https://my-tool.example', logoUrl: '', categoryId: 2 });
    component.submit();
    expect(api.create).toHaveBeenCalledWith(expect.objectContaining({ name: 'My Tool', categoryId: 2 }));
    expect(component.notice()).toContain('pending and unpublished');

    component.edit(tool);
    expect(api.get).toHaveBeenCalledWith(tool.id);
    expect(component.form.controls.name.value).toBe(tool.name);
    expect(component.form.contains('verificationStatus')).toBe(false);
    component.form.controls.name.setValue('Changed name');
    component.submit();
    expect(api.update).toHaveBeenCalledWith(tool.id, expect.objectContaining({ name: 'Changed name' }));
  });

  it('shows an error and provides a retry when listing fails', () => {
    api.list.mockReturnValueOnce(throwError(() => new Error('offline')));
    fixture.componentInstance.load();
    expect(fixture.componentInstance.error()).toContain('could not be loaded');
  });

  it('displays 409 form submission errors near the form without triggering list-level error', () => {
    api.create.mockReturnValueOnce(
      throwError(() => new HttpErrorResponse({ status: 409, error: { detail: 'Official URL already exists.' } }))
    );
    const component = fixture.componentInstance;
    component.startCreate();
    component.form.setValue({
      name: 'Duplicate Tool',
      shortDescription: 'Desc',
      description: '',
      officialUrl: 'https://dup.example',
      logoUrl: '',
      categoryId: 2,
    });
    component.submit();
    fixture.detectChanges();

    expect(component.saving()).toBe(false);
    expect(component.formError()).toBe('Official URL already exists.');
    expect(component.error()).toBeNull();
    expect(fixture.nativeElement.querySelector('.tool-form .error')?.textContent).toContain('Official URL already exists.');
  });
});
