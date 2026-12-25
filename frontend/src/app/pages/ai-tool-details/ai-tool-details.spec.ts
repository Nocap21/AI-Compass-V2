import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { API_BASE_URL } from '../../config/api.config';
import type { ToolDetail } from '../../models/tool-detail';
import { ToolComparisonService } from '../../services/tool-comparison.service';
import { ToolBookmarkService } from '../../services/tool-bookmark.service';
import { AiToolDetails } from './ai-tool-details';

describe('AiToolDetails', () => {
  let fixture: ComponentFixture<AiToolDetails>;
  let httpTestingController: HttpTestingController;
  const params$ = new BehaviorSubject(convertToParamMap({ slug: 'word-helper' }));
  const tool: ToolDetail = {
    id: 11,
    name: 'Word Helper',
    slug: 'word-helper',
    shortDescription: 'A writing assistant.',
    description: 'Full tool description.',
    officialUrl: 'https://example.test/word-helper',
    logoUrl: null,
    category: { id: 1, name: 'Writing', slug: 'writing', description: null },
  };

  beforeEach(async () => {
    sessionStorage.removeItem(ToolComparisonService.storageKey);
    localStorage.removeItem(ToolBookmarkService.storageKey);
    params$.next(convertToParamMap({ slug: 'word-helper' }));
    await TestBed.configureTestingModule({
      imports: [AiToolDetails],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { paramMap: params$.asObservable() } },
      ],
    }).compileComponents();

    httpTestingController = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(AiToolDetails);
    fixture.detectChanges();
  });

  afterEach(() => {
    httpTestingController.verify();
    sessionStorage.removeItem(ToolComparisonService.storageKey);
    localStorage.removeItem(ToolBookmarkService.storageKey);
  });

  function expectDetail(slug = 'word-helper') {
    return httpTestingController.expectOne(`${API_BASE_URL}/tools/${encodeURIComponent(slug)}`);
  }

  it('shows loading while slug-based detail data is pending', () => {
    expect(fixture.nativeElement.textContent).toContain('Loading AI tool');
    expectDetail().flush(tool);
  });

  it('loads and displays tool details from the slug endpoint', async () => {
    expectDetail().flush(tool);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Word Helper');
    expect(fixture.nativeElement.textContent).toContain('A writing assistant.');
    expect(fixture.nativeElement.textContent).toContain('Full tool description.');
    expect(fixture.nativeElement.textContent).toContain('Writing');
    expect((fixture.nativeElement.querySelector('.back-link') as HTMLAnchorElement).getAttribute('href'))
      .toBe('/ai-tools');
    expect(fixture.nativeElement.querySelector('.back-link')?.getAttribute('queryParamsHandling')).toBe('preserve');
  });

  it('loads a new tool when the route slug changes without recreating the component', async () => {
    expectDetail().flush(tool);
    await fixture.whenStable();
    params$.next(convertToParamMap({ slug: 'another-tool' }));
    expectDetail('another-tool').flush({ ...tool, slug: 'another-tool', name: 'Another Tool' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Another Tool');
  });

  it('shows a retryable error state and retries the current slug', async () => {
    expectDetail().flush({ title: 'Unavailable' }, { status: 503, statusText: 'Unavailable' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('AI tool details could not be loaded.');

    (fixture.nativeElement.querySelector('button') as HTMLButtonElement).click();
    expectDetail().flush(tool);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Word Helper');
  });

  it('renders the not-found state for a 404 response', async () => {
    expectDetail().flush({ title: 'AI tool not found' }, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('AI tool not found');
    expect(fixture.nativeElement.querySelector('.detail-state button')).toBeNull();
  });

  it('keeps external official website links safe', async () => {
    expectDetail().flush(tool);
    await fixture.whenStable();
    fixture.detectChanges();
    const link = fixture.nativeElement.querySelector('.official-link[href]') as HTMLAnchorElement;
    expect(link.href).toBe(tool.officialUrl);
    expect(link.target).toBe('_blank');
    expect(link.rel).toBe('noopener noreferrer');
  });

  it('adds and removes the current slug from comparison and enforces the selection limit', async () => {
    expectDetail().flush(tool);
    await fixture.whenStable();
    fixture.detectChanges();
    const service = TestBed.inject(ToolComparisonService);
    const button = fixture.nativeElement.querySelector('.comparison-button') as HTMLButtonElement;

    button.click();
    fixture.detectChanges();
    expect(service.getSelectedSlugs()).toEqual(['word-helper']);
    expect(button.textContent).toContain('Remove from comparison');
    button.click();
    fixture.detectChanges();
    expect(service.getSelectedSlugs()).toEqual([]);

    service.add('other-tool-one');
    service.add('other-tool-two');
    fixture.detectChanges();
    expect(button.disabled).toBe(true);
    expect(fixture.nativeElement.textContent).toContain('You can compare up to two tools');
  });

  it('keeps detail bookmark state synchronized and toggles the current slug', async () => {
    expectDetail().flush(tool);
    await fixture.whenStable();
    fixture.detectChanges();
    const bookmark = fixture.nativeElement.querySelector('.bookmark-button') as HTMLButtonElement;
    const service = TestBed.inject(ToolBookmarkService);

    bookmark.click();
    fixture.detectChanges();
    expect(service.isBookmarked('word-helper')).toBe(true);
    expect(bookmark.getAttribute('aria-pressed')).toBe('true');
    expect(bookmark.getAttribute('aria-label')).toBe('Remove Word Helper bookmark');

    bookmark.click();
    fixture.detectChanges();
    expect(service.isBookmarked('word-helper')).toBe(false);
  });

  it('displays the API-provided logo with descriptive alternative text', async () => {
    const logoUrl = 'https://example.test/word-helper.svg';
    expectDetail().flush({ ...tool, logoUrl });
    await fixture.whenStable();
    fixture.detectChanges();

    const logo = fixture.nativeElement.querySelector('.tool-logo') as HTMLImageElement;
    expect(logo.getAttribute('src')).toBe(logoUrl);
    expect(logo.alt).toBe('Word Helper logo');
  });

  it('handles missing optional detail fields without rendering empty metadata or links', async () => {
    expectDetail().flush({
      ...tool,
      shortDescription: '',
      description: null,
      officialUrl: '',
      logoUrl: null,
      category: null,
    });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('.tool-mark')?.textContent).toContain('W');
    expect(fixture.nativeElement.querySelector('.tool-category')).toBeNull();
    expect(fixture.nativeElement.querySelector('.short-description')).toBeNull();
    expect(fixture.nativeElement.querySelector('.profile-information')).toBeNull();
    expect(fixture.nativeElement.querySelector('a.official-link[href]')).toBeNull();
  });

  it('falls back to initial monogram when detail logo image fails to load', async () => {
    expectDetail().flush({ ...tool, logoUrl: 'https://example.test/broken.svg' });
    await fixture.whenStable();
    fixture.detectChanges();

    const logo = fixture.nativeElement.querySelector('.tool-logo') as HTMLImageElement | null;
    expect(logo).not.toBeNull();
    logo!.dispatchEvent(new Event('error'));
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('.tool-logo')).toBeNull();
    expect(fixture.nativeElement.querySelector('.tool-mark')?.textContent?.trim()).toBe('W');
  });
});
