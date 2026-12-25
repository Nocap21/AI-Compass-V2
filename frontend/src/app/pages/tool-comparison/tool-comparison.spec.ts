import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { API_BASE_URL } from '../../config/api.config';
import type { ToolDetail } from '../../models/tool-detail';
import { AiToolService } from '../../services/ai-tool.service';
import { ToolComparisonService } from '../../services/tool-comparison.service';
import { ToolComparison } from './tool-comparison';

describe('ToolComparison', () => {
  let fixture: ComponentFixture<ToolComparison> | undefined;
  let httpTestingController: HttpTestingController;
  let comparison: ToolComparisonService;

  const wordHelper: ToolDetail = {
    id: 11,
    name: 'Word Helper',
    slug: 'word-helper',
    shortDescription: 'A writing assistant.',
    description: 'Full writing description.',
    officialUrl: 'https://example.test/word-helper',
    logoUrl: null,
    category: { id: 1, name: 'Writing', slug: 'writing', description: null },
  };
  const codeHelper: ToolDetail = {
    id: 12,
    name: 'Code Helper',
    slug: 'code-helper',
    shortDescription: 'A coding assistant.',
    description: null,
    officialUrl: 'https://example.test/code-helper',
    logoUrl: 'https://example.test/code-helper.svg',
    category: null,
  };

  beforeEach(async () => {
    sessionStorage.removeItem(ToolComparisonService.storageKey);
    await TestBed.configureTestingModule({
      imports: [ToolComparison],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    httpTestingController = TestBed.inject(HttpTestingController);
    comparison = TestBed.inject(ToolComparisonService);
  });

  afterEach(() => {
    httpTestingController.verify();
    sessionStorage.removeItem(ToolComparisonService.storageKey);
  });

  function render(): ComponentFixture<ToolComparison> {
    fixture = TestBed.createComponent(ToolComparison);
    fixture.detectChanges();
    return fixture;
  }

  function expectTool(slug: string) {
    return httpTestingController.expectOne(`${API_BASE_URL}/tools/${encodeURIComponent(slug)}`);
  }

  it('shows a catalog link when no tools are selected', () => {
    const page = render();
    expect(page.nativeElement.textContent).toContain('No tools selected');
    expect(page.nativeElement.querySelector('.empty-state a')?.getAttribute('href')).toBe('/ai-tools');
  });

  it('compares one selected tool, provides safe website access, and supports removal', async () => {
    comparison.add('word-helper');
    const page = render();
    expectTool('word-helper').flush(wordHelper);
    await page.whenStable();
    page.detectChanges();

    expect(page.nativeElement.textContent).toContain('Word Helper');
    expect(page.nativeElement.textContent).toContain('Select one more tool');
    const site = page.nativeElement.querySelector('td a') as HTMLAnchorElement;
    expect(site.href).toBe(wordHelper.officialUrl);
    expect(site.target).toBe('_blank');
    expect(site.rel).toBe('noopener noreferrer');

    (page.nativeElement.querySelector('.remove-button') as HTMLButtonElement).click();
    page.detectChanges();
    expect(comparison.getSelectedSlugs()).toEqual([]);
    expect(page.nativeElement.textContent).toContain('No tools selected');
  });

  it('compares two current API records and shows unavailable optional fields clearly', async () => {
    comparison.add('word-helper');
    comparison.add('code-helper');
    const page = render();
    expectTool('word-helper').flush(wordHelper);
    expectTool('code-helper').flush(codeHelper);
    await page.whenStable();
    page.detectChanges();

    expect(page.nativeElement.querySelectorAll('thead th').length).toBe(3);
    expect(page.nativeElement.textContent).toContain('Writing');
    expect(page.nativeElement.textContent).toContain('Not provided');
    expect(page.nativeElement.querySelector('.tool-logo')?.getAttribute('src')).toBe(codeHelper.logoUrl);
    expect(page.nativeElement.querySelector('.replace-link')?.getAttribute('href')).toContain('/ai-tools?replace=word-helper');
    expect(page.nativeElement.querySelector('.selection-hint')).toBeNull();
  });

  it('shows unavailable selections after a not-found response and allows removal', async () => {
    comparison.add('word-helper');
    comparison.add('removed-tool');
    const page = render();
    expectTool('word-helper').flush(wordHelper);
    expectTool('removed-tool').flush({ title: 'Not Found' }, { status: 404, statusText: 'Not Found' });
    await page.whenStable();
    page.detectChanges();

    expect(page.nativeElement.textContent).toContain('Tool unavailable');
    expect(page.nativeElement.textContent).toContain('no longer publicly available');
    const removeButtons = page.nativeElement.querySelectorAll('.remove-button') as NodeListOf<HTMLButtonElement>;
    removeButtons[1].click();
    expect(comparison.getSelectedSlugs()).toEqual(['word-helper']);
    expectTool('word-helper').flush(wordHelper);
    await page.whenStable();
    page.detectChanges();
    expect(page.nativeElement.querySelectorAll('.remove-button').length).toBe(1);
  });

  it('shows a retryable generic state when the API request fails', async () => {
    comparison.add('word-helper');
    const page = render();
    expectTool('word-helper').flush({ title: 'Unavailable' }, { status: 503, statusText: 'Unavailable' });
    await page.whenStable();
    page.detectChanges();
    expect(page.nativeElement.textContent).toContain('Tool comparison could not be loaded.');

    (page.nativeElement.querySelector('.state-panel button') as HTMLButtonElement).click();
    expectTool('word-helper').flush(wordHelper);
    await page.whenStable();
    page.detectChanges();
    expect(page.nativeElement.textContent).toContain('Word Helper');
  });

  it('clears all selected slugs from the page', async () => {
    comparison.add('word-helper');
    comparison.add('code-helper');
    const page = render();
    expectTool('word-helper').flush(wordHelper);
    expectTool('code-helper').flush(codeHelper);
    await page.whenStable();
    page.detectChanges();
    (page.nativeElement.querySelector('.clear-button') as HTMLButtonElement).click();
    page.detectChanges();
    expect(comparison.getSelectedSlugs()).toEqual([]);
    expect(page.nativeElement.textContent).toContain('No tools selected');
  });

  it('falls back to initial monogram when comparison logo image fails to load', async () => {
    comparison.add('code-helper');
    const page = render();
    expectTool('code-helper').flush(codeHelper);
    await page.whenStable();
    page.detectChanges();

    const logo = page.nativeElement.querySelector('.tool-logo') as HTMLImageElement | null;
    expect(logo).not.toBeNull();
    logo!.dispatchEvent(new Event('error'));
    page.detectChanges();

    expect(page.nativeElement.querySelector('.tool-logo')).toBeNull();
    expect(page.nativeElement.querySelector('.tool-mark')?.textContent?.trim()).toBe('C');
  });
});
