import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { API_BASE_URL } from '../../config/api.config';
import type { ToolDetail } from '../../models/tool-detail';
import { ToolBookmarkService } from '../../services/tool-bookmark.service';
import { Bookmarks } from './bookmarks';

describe('Bookmarks', () => {
  let httpTestingController: HttpTestingController;
  let bookmarks: ToolBookmarkService;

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
    localStorage.removeItem(ToolBookmarkService.storageKey);
    await TestBed.configureTestingModule({
      imports: [Bookmarks],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    httpTestingController = TestBed.inject(HttpTestingController);
    bookmarks = TestBed.inject(ToolBookmarkService);
  });

  afterEach(() => {
    httpTestingController.verify();
    localStorage.removeItem(ToolBookmarkService.storageKey);
  });

  function render(): ComponentFixture<Bookmarks> {
    const fixture = TestBed.createComponent(Bookmarks);
    fixture.detectChanges();
    return fixture;
  }

  function expectTool(slug: string) {
    return httpTestingController.expectOne(`${API_BASE_URL}/tools/${encodeURIComponent(slug)}`);
  }

  it('shows an empty state and a link to explore tools', () => {
    const fixture = render();
    expect(fixture.nativeElement.textContent).toContain('No bookmarks yet');
    expect(fixture.nativeElement.textContent).toContain('0 bookmarked tools');
    expect(fixture.nativeElement.querySelector('.empty-state a')?.getAttribute('href')).toBe('/ai-tools');
  });

  it('loads API tool data, preserves bookmark order, and renders safe external links', async () => {
    bookmarks.add('word-helper');
    bookmarks.add('code-helper');
    const fixture = render();
    expect(fixture.nativeElement.textContent).toContain('Loading your bookmarks');
    const wordRequest = expectTool('word-helper');
    const codeRequest = expectTool('code-helper');
    codeRequest.flush(codeHelper);
    wordRequest.flush(wordHelper);
    await fixture.whenStable();
    fixture.detectChanges();

    const titles = Array.from(
      fixture.nativeElement.querySelectorAll('.bookmark-card h2') as NodeListOf<HTMLHeadingElement>,
    ).map((title) => title.textContent?.trim());
    expect(titles).toEqual(['Word Helper', 'Code Helper']);
    expect(fixture.nativeElement.textContent).toContain('Writing');
    expect(fixture.nativeElement.querySelector('.tool-logo')?.getAttribute('src')).toBe(codeHelper.logoUrl);
    const detailLink = fixture.nativeElement.querySelector('.primary-link') as HTMLAnchorElement;
    expect(detailLink.getAttribute('href')).toBe('/ai-tools/word-helper');
    const officialLink = fixture.nativeElement.querySelector('.secondary-link') as HTMLAnchorElement;
    expect(officialLink.href).toBe(wordHelper.officialUrl);
    expect(officialLink.target).toBe('_blank');
    expect(officialLink.rel).toBe('noopener noreferrer');
    expect(fixture.nativeElement.textContent).toContain('2 bookmarked tools');
  });

  it('shows an unavailable stale bookmark and lets the visitor remove it', async () => {
    bookmarks.add('deleted-tool');
    const fixture = render();
    expectTool('deleted-tool').flush({ title: 'Not Found' }, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Saved tool unavailable');
    expect(fixture.nativeElement.textContent).toContain('no longer publicly available');

    (fixture.nativeElement.querySelector('.unavailable-card button') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(bookmarks.count()).toBe(0);
    expect(fixture.nativeElement.textContent).toContain('No bookmarks yet');
  });

  it('shows a generic API error and retries the saved slug', async () => {
    bookmarks.add('word-helper');
    const fixture = render();
    expectTool('word-helper').flush({ title: 'Unavailable' }, { status: 503, statusText: 'Unavailable' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Bookmarks could not be loaded right now.');

    (fixture.nativeElement.querySelector('.state-panel button') as HTMLButtonElement).click();
    expectTool('word-helper').flush(wordHelper);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Word Helper');
  });

  it('removes an individual bookmark and clears all remaining bookmarks immediately', async () => {
    bookmarks.add('word-helper');
    bookmarks.add('code-helper');
    const fixture = render();
    expectTool('word-helper').flush(wordHelper);
    expectTool('code-helper').flush(codeHelper);
    await fixture.whenStable();
    fixture.detectChanges();

    const removeButtons = fixture.nativeElement.querySelectorAll('.bookmark-card .remove-button') as NodeListOf<HTMLButtonElement>;
    removeButtons[0].click();
    fixture.detectChanges();
    expect(bookmarks.getBookmarkedSlugs()).toEqual(['code-helper']);
    expect(fixture.nativeElement.textContent).not.toContain('Word Helper');
    expect(fixture.nativeElement.textContent).toContain('1 bookmarked tool');

    (fixture.nativeElement.querySelector('.clear-button') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(bookmarks.count()).toBe(0);
    expect(fixture.nativeElement.textContent).toContain('No bookmarks yet');
  });

  it('falls back to initial monogram when logo image fails to load', async () => {
    bookmarks.add('word-helper');
    const fixture = render();
    expectTool('word-helper').flush({ ...wordHelper, logoUrl: 'https://example.test/word-helper.svg' });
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
