import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ToolComparisonService } from '../../services/tool-comparison.service';
import { ComparisonBar } from './comparison-bar';

describe('ComparisonBar', () => {
  let comparison: ToolComparisonService;

  beforeEach(async () => {
    sessionStorage.removeItem(ToolComparisonService.storageKey);
    await TestBed.configureTestingModule({
      imports: [ComparisonBar],
      providers: [provideRouter([])],
    }).compileComponents();
    comparison = TestBed.inject(ToolComparisonService);
  });

  afterEach(() => {
    sessionStorage.removeItem(ToolComparisonService.storageKey);
  });

  it('stays hidden when empty and enables Compare only when 2 tools are selected', () => {
    const fixture = TestBed.createComponent(ComparisonBar);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.comparison-bar')).toBeNull();

    comparison.add('alpha', 'Alpha Tool');
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.comparison-bar')).not.toBeNull();
    expect(fixture.nativeElement.textContent).toContain('1/2');
    expect(fixture.nativeElement.textContent).toContain('Alpha Tool');
    const disabledCompare = fixture.nativeElement.querySelector('button.compare-link') as HTMLButtonElement;
    expect(disabledCompare).not.toBeNull();
    expect(disabledCompare.disabled).toBe(true);

    comparison.add('beta', 'Beta Tool');
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('2/2');
    expect(fixture.nativeElement.textContent).toContain('Beta Tool');
    const compareLink = fixture.nativeElement.querySelector('a.compare-link') as HTMLAnchorElement;
    expect(compareLink).not.toBeNull();
    expect(compareLink.getAttribute('href')).toBe('/compare');
  });

  it('removes individual tools and clears all selections', () => {
    const fixture = TestBed.createComponent(ComparisonBar);
    comparison.add('alpha', 'Alpha Tool');
    comparison.add('beta', 'Beta Tool');
    fixture.detectChanges();

    const removeAlpha = fixture.nativeElement.querySelector('.chip-remove') as HTMLButtonElement;
    removeAlpha.click();
    fixture.detectChanges();
    expect(comparison.getSelectedSlugs()).toEqual(['beta']);
    expect(fixture.nativeElement.textContent).toContain('1/2');

    const clearAll = fixture.nativeElement.querySelector('.clear-all-button') as HTMLButtonElement;
    clearAll.click();
    fixture.detectChanges();
    expect(comparison.getSelectedSlugs()).toEqual([]);
    expect(fixture.nativeElement.querySelector('.comparison-bar')).toBeNull();
  });
});
