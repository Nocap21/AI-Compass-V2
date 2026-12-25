import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';
import type { AdminCategory } from '../../models/admin-category';
import { AdminCategoryService } from '../../services/admin-category.service';
import { AdminCategories } from './admin-categories';

describe('AdminCategories', () => {
  let fixture: ComponentFixture<AdminCategories>;
  let api: { list: ReturnType<typeof vi.fn>; get: ReturnType<typeof vi.fn>; create: ReturnType<typeof vi.fn>; update: ReturnType<typeof vi.fn> };
  const category: AdminCategory = {
    id: 4, name: 'Writing', slug: 'writing', description: 'Writing tools', isActive: true,
    toolCount: 3, createdAt: '2026-01-01T00:00:00Z', updatedAt: null,
  };

  beforeEach(async () => {
    api = {
      list: vi.fn(() => of([category])), get: vi.fn(() => of(category)),
      create: vi.fn(() => of(category)), update: vi.fn(() => of(category)),
    };
    await TestBed.configureTestingModule({
      imports: [AdminCategories], providers: [provideRouter([]), { provide: AdminCategoryService, useValue: api }],
    }).compileComponents();
    fixture = TestBed.createComponent(AdminCategories);
    fixture.detectChanges();
  });

  it('renders all category metadata and debounces search by name', () => {
    expect(fixture.nativeElement.textContent).toContain('writing');
    expect(fixture.nativeElement.textContent).toContain('Writing tools');
    expect(fixture.nativeElement.textContent).toContain('3');

    vi.useFakeTimers();
    try {
      const initialCalls = api.list.mock.calls.length;
      fixture.componentInstance.searchFor('w');
      fixture.componentInstance.searchFor('wr');
      fixture.componentInstance.searchFor('writ');
      expect(api.list.mock.calls.length).toBe(initialCalls);

      vi.advanceTimersByTime(300);
      expect(api.list.mock.calls.length).toBe(initialCalls + 1);
      expect(api.list).toHaveBeenLastCalledWith('writ');
    } finally {
      vi.useRealTimers();
    }
  });

  it('validates creation, saves edits, and provides no deletion control', () => {
    const component = fixture.componentInstance;
    component.startCreate();
    component.submit();
    expect(api.create).not.toHaveBeenCalled();
    component.form.setValue({ name: 'Audio', description: '' });
    component.submit();
    expect(api.create).toHaveBeenCalledWith({ name: 'Audio', description: null });

    component.edit(category);
    expect(api.get).toHaveBeenCalledWith(category.id);
    expect(component.form.controls.name.value).toBe(category.name);
    component.form.controls.name.setValue('Writing Helpers');
    component.submit();
    expect(api.update).toHaveBeenCalledWith(category.id, { name: 'Writing Helpers', description: category.description });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('button[aria-label*="delete" i]')).toBeNull();
    expect(fixture.nativeElement.textContent).not.toContain('Delete Category');
  });

  it('shows loading, empty and error feedback with a retry control', () => {
    const pending = new Subject<AdminCategory[]>();
    api.list.mockReturnValueOnce(pending);
    fixture.componentInstance.load();
    expect(fixture.componentInstance.loading()).toBe(true);
    pending.next([category]);
    pending.complete();
    expect(fixture.componentInstance.loading()).toBe(false);

    api.list.mockReturnValueOnce(of([]));
    fixture.componentInstance.load();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('No categories match');
    api.list.mockReturnValueOnce(throwError(() => new Error('offline')));
    fixture.componentInstance.load();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[role="alert"]')).not.toBeNull();
    expect(fixture.nativeElement.textContent).toContain('Retry');
  });
});
