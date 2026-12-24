import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController, TestRequest } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { Router } from '@angular/router';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { API_BASE_URL } from '../../config/api.config';
import type { Category } from '../../models/category';
import type { PagedResponse } from '../../models/paged-response';
import type { ToolListItem } from '../../models/tool-list-item';
import { ToolComparisonService } from '../../services/tool-comparison.service';
import { ToolBookmarkService } from '../../services/tool-bookmark.service';
import { AiTools } from './ai-tools';

describe('AiTools', () => {
  let component: AiTools;
  let fixture: ComponentFixture<AiTools>;
  let httpTestingController: HttpTestingController;

  const categories: Category[] = [
    { id: 1, name: 'Writing', slug: 'writing', description: null },
    { id: 2, name: 'Coding', slug: 'coding', description: null },
  ];
  const tools: ToolListItem[] = [
    {
      id: 11,
      name: 'Word Helper',
      slug: 'word-helper',
      shortDescription: 'A writing assistant.',
      officialUrl: 'https://example.test/word-helper',
      logoUrl: null,
      category: categories[0],
      createdAt: '2026-01-02T03:04:05+00:00',
    },
  ];

  beforeEach(async () => {
    sessionStorage.removeItem(ToolComparisonService.storageKey);
    localStorage.removeItem(ToolBookmarkService.storageKey);
    await TestBed.configureTestingModule({
      imports: [AiTools],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    httpTestingController = TestBed.inject(HttpTestingController);
    vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    fixture = TestBed.createComponent(AiTools);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  afterEach(() => {
    httpTestingController.verify();
    sessionStorage.removeItem(ToolComparisonService.storageKey);
    localStorage.removeItem(ToolBookmarkService.storageKey);
  });

  function expectCategoryRequest() {
    return httpTestingController.expectOne(`${API_BASE_URL}/categories`);
  }

  function expectToolRequest(matcher?: (request: TestRequest['request']) => boolean) {
    return httpTestingController.expectOne((request) =>
      request.url === `${API_BASE_URL}/tools` && (!matcher || matcher(request)),
    );
  }

  function pageResponse(
    items: ToolListItem[] = tools,
    page = 1,
    totalCount = items.length,
    totalPages = totalCount === 0 ? 0 : 1,
    pageSize = 20,
  ): PagedResponse<ToolListItem> {
    return { items, page, pageSize, totalCount, totalPages };
  }

  async function loadCategoriesAndTools(response = pageResponse()) {
    expectCategoryRequest().flush(categories);
    expectToolRequest().flush(response);
    await fixture.whenStable();
    fixture.detectChanges();
  }

  
it('loads and displays API tools with category information and pagination metadata', async () => {
  await loadCategoriesAndTools(pageResponse(tools, 1, 21, 2));

  expect(component.tools).toEqual(tools);
  expect(component.totalCount).toBe(21);
  expect(fixture.nativeElement.textContent).toContain('Word Helper');
  expect(fixture.nativeElement.textContent).toContain('Writing');
  expect(fixture.nativeElement.textContent).toContain('21 AI tools found');
  expect(fixture.nativeElement.querySelector('.pagination')?.textContent).toContain('Page 1 of 2');

  const detailsLink = fixture.nativeElement.querySelector('.tool-card-main') as HTMLAnchorElement;

  expect(detailsLink.getAttribute('href')).toBe('/ai-tools/word-helper');
  expect(detailsLink.getAttribute('aria-label')).toBe('View Word Helper details');
  expect(detailsLink.getAttribute('queryParamsHandling')).toBe('preserve');

  const officialLink = fixture.nativeElement.querySelector(
    '.tool-actions a.visit-link',
  ) as HTMLAnchorElement;

  expect(officialLink).not.toBeNull();
  expect(officialLink.href).toBe(tools[0].officialUrl);
  expect(officialLink.target).toBe('_blank');
  expect(officialLink.rel).toBe('noopener noreferrer');
});


  it('integrates card selections, selected state, limit messaging, and comparison navigation', async () => {
    const comparisonTools: ToolListItem[] = [
      tools[0],
      { ...tools[0], id: 12, name: 'Code Helper', slug: 'code-helper' },
      { ...tools[0], id: 13, name: 'Image Helper', slug: 'image-helper' },
    ];
    await loadCategoriesAndTools(pageResponse(comparisonTools));
    const buttons = fixture.nativeElement.querySelectorAll('.comparison-toggle') as NodeListOf<HTMLButtonElement>;

    buttons[0].click();
    buttons[1].click();
    fixture.detectChanges();
    expect(TestBed.inject(ToolComparisonService).getSelectedSlugs()).toEqual(['word-helper', 'code-helper']);
    expect(fixture.nativeElement.textContent).toContain('Maximum reached');
    expect(buttons[2].disabled).toBe(true);
    expect(fixture.nativeElement.querySelector('.comparison-summary a')?.getAttribute('href')).toBe('/compare');

    buttons[0].click();
    fixture.detectChanges();
    expect(TestBed.inject(ToolComparisonService).getSelectedSlugs()).toEqual(['code-helper']);
    expect(buttons[2].disabled).toBe(false);
  });

  it('toggles a bookmark on the card without changing its slug navigation', async () => {
    await loadCategoriesAndTools();
    const bookmark = fixture.nativeElement.querySelector('.bookmark-toggle') as HTMLButtonElement;
    expect(bookmark.getAttribute('aria-pressed')).toBe('false');

    bookmark.click();
    fixture.detectChanges();
    expect(TestBed.inject(ToolBookmarkService).isBookmarked('word-helper')).toBe(true);
    expect(bookmark.getAttribute('aria-pressed')).toBe('true');
    expect(bookmark.getAttribute('aria-label')).toBe('Remove Word Helper bookmark');
    expect(fixture.nativeElement.querySelector('.tool-card-main')?.getAttribute('href')).toBe('/ai-tools/word-helper');

    bookmark.click();
    fixture.detectChanges();
    expect(TestBed.inject(ToolBookmarkService).isBookmarked('word-helper')).toBe(false);
  });

  it('shows initial tool loading and category states while requests are pending', async () => {
    expect(fixture.nativeElement.textContent).toContain('Loading categories');
    expect(fixture.nativeElement.textContent).toContain('Loading AI tools');
    expectCategoryRequest().flush(categories);
    expectToolRequest().flush(pageResponse());
    await fixture.whenStable();
  });

  it('debounces server-side search by 300 ms and sends the search parameter', async () => {
    await loadCategoriesAndTools();
    const search = fixture.nativeElement.querySelector('#tool-search') as HTMLInputElement;
    search.value = 'image maker';
    search.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    await new Promise((resolve) => setTimeout(resolve, 320));
    const request = expectToolRequest((req) => req.params.get('search') === 'image maker');
    expect(request.request.params.get('page')).toBe('1');
    request.flush(pageResponse([], 1, 0, 0));
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('No AI tools found.');
  });

  it('combines search and category filters and preserves the other filter when clearing either', async () => {
    await loadCategoriesAndTools();

    component.selectCategory(2);
    expectToolRequest((req) => req.params.get('categoryId') === '2').flush(pageResponse());
    await fixture.whenStable();

    const search = fixture.nativeElement.querySelector('#tool-search') as HTMLInputElement;
    search.value = 'code assistant';
    search.dispatchEvent(new Event('input'));
    await new Promise((resolve) => setTimeout(resolve, 320));
    const combined = expectToolRequest((req) =>
      req.params.get('search') === 'code assistant' && req.params.get('categoryId') === '2',
    );
    combined.flush(pageResponse(tools, 1, 41, 3));
    await fixture.whenStable();
    fixture.detectChanges();

    component.goToPage(2);
    const secondCombinedPage = expectToolRequest((req) =>
      req.params.get('page') === '2' &&
      req.params.get('search') === 'code assistant' &&
      req.params.get('categoryId') === '2' &&
      req.params.get('sortBy') === 'name' &&
      req.params.get('sortDirection') === 'asc' &&
      req.params.get('pageSize') === '20',
    );
    secondCombinedPage.flush(pageResponse(tools, 2, 41, 3));
    await fixture.whenStable();
    fixture.detectChanges();
    expect(TestBed.inject(Router).navigate).toHaveBeenLastCalledWith(
      [],
      expect.objectContaining({
        replaceUrl: true,
        queryParams: {
          search: 'code assistant',
          categoryId: 2,
          page: 2,
          pageSize: null,
          sortBy: null,
          sortDirection: null,
        },
      }),
    );

    (fixture.nativeElement.querySelector('.clear-search') as HTMLButtonElement).click();
    const categoryOnly = expectToolRequest((req) => req.params.get('categoryId') === '2');
    expect(categoryOnly.request.params.has('search')).toBe(false);
    categoryOnly.flush(pageResponse());
    await fixture.whenStable();

    search.value = 'code assistant';
    search.dispatchEvent(new Event('input'));
    await new Promise((resolve) => setTimeout(resolve, 320));
    expectToolRequest((req) => req.params.has('categoryId')).flush(pageResponse());
    await fixture.whenStable();
    fixture.detectChanges();

    const allButton = Array.from(
      fixture.nativeElement.querySelectorAll('.category-list button') as NodeListOf<HTMLButtonElement>,
    ).find((button) => button.textContent?.trim() === 'All')!;
    allButton.click();
    const searchOnly = expectToolRequest((req) => req.params.get('search') === 'code assistant');
    expect(searchOnly.request.params.has('categoryId')).toBe(false);
    searchOnly.flush(pageResponse());
    await fixture.whenStable();
  });

  it('clears search and category together with one unfiltered request', async () => {
    await loadCategoriesAndTools();
    component.selectCategory(2);
    expectToolRequest().flush(pageResponse());
    await fixture.whenStable();

    const search = fixture.nativeElement.querySelector('#tool-search') as HTMLInputElement;
    search.value = 'code assistant';
    search.dispatchEvent(new Event('input'));
    await new Promise((resolve) => setTimeout(resolve, 320));
    expectToolRequest().flush(pageResponse());
    await fixture.whenStable();
    fixture.detectChanges();

    (fixture.nativeElement.querySelector('.clear-filters') as HTMLButtonElement).click();
    const reset = expectToolRequest();
    expect(reset.request.params.has('search')).toBe(false);
    expect(reset.request.params.has('categoryId')).toBe(false);
    reset.flush(pageResponse());
    await fixture.whenStable();
    expect(component.searchTerm).toBe('');
    expect(component.selectedCategoryId).toBeNull();
  });

  it('sends the numeric category ID and resets pagination when category changes', async () => {
    await loadCategoriesAndTools(pageResponse(tools, 1, 41, 3));
    component.goToPage(2);
    const pageTwo = expectToolRequest((req) => req.params.get('page') === '2');
    pageTwo.flush(pageResponse(tools, 2, 41, 3));
    await fixture.whenStable();

    const codingButton = Array.from(
      fixture.nativeElement.querySelectorAll('.category-list button') as NodeListOf<HTMLButtonElement>,
    ).find((button) => button.textContent?.trim() === 'Coding')!;
    codingButton.click();
    const request = expectToolRequest((req) => req.params.get('categoryId') === '2');
    expect(request.request.params.get('page')).toBe('1');
    request.flush(pageResponse([], 1, 0, 0));
    await fixture.whenStable();
    expect(component.selectedCategoryId).toBe(2);
  });

  it('sends supported sorting values and resets to page one', async () => {
    await loadCategoriesAndTools(pageResponse(tools, 1, 41, 3));
    component.goToPage(2);
    expectToolRequest((req) => req.params.get('page') === '2').flush(pageResponse(tools, 2, 41, 3));

    const sortBy = fixture.nativeElement.querySelector('[aria-label="Sort by"]') as HTMLSelectElement;
    sortBy.value = 'createdAt';
    sortBy.dispatchEvent(new Event('change'));
    const byDate = expectToolRequest((req) => req.params.get('sortBy') === 'createdAt');
    expect(byDate.request.params.get('page')).toBe('1');
    byDate.flush(pageResponse());

    const direction = fixture.nativeElement.querySelector('[aria-label="Sort direction"]') as HTMLSelectElement;
    direction.value = 'desc';
    direction.dispatchEvent(new Event('change'));
    const descending = expectToolRequest((req) => req.params.get('sortDirection') === 'desc');
    expect(descending.request.params.get('sortBy')).toBe('createdAt');
    descending.flush(pageResponse());
    await fixture.whenStable();
  });

  it('paginates and disables controls at the first and last pages', async () => {
    await loadCategoriesAndTools(pageResponse(tools, 1, 21, 2));
    let buttons = fixture.nativeElement.querySelectorAll('.pagination button') as NodeListOf<HTMLButtonElement>;
    expect(buttons[0].disabled).toBe(true);
    expect(buttons[1].disabled).toBe(false);

    buttons[1].click();
    expectToolRequest((req) => req.params.get('page') === '2').flush(pageResponse(tools, 2, 21, 2));
    await fixture.whenStable();
    fixture.detectChanges();
    buttons = fixture.nativeElement.querySelectorAll('.pagination button') as NodeListOf<HTMLButtonElement>;
    expect(buttons[0].disabled).toBe(false);
    expect(buttons[1].disabled).toBe(true);
    component.goToPage(0);
    component.goToPage(3);
  });

  it('changes page size within the API limit and resets to page one', async () => {
    await loadCategoriesAndTools(pageResponse(tools, 1, 101, 6));
    component.selectCategory(2);
    expectToolRequest((req) => req.params.get('categoryId') === '2').flush(pageResponse(tools, 1, 101, 6));
    await fixture.whenStable();

    component.goToPage(3);
    expectToolRequest((req) => req.params.get('page') === '3').flush(pageResponse(tools, 3, 101, 6));
    await fixture.whenStable();
    fixture.detectChanges();

    const pageSize = fixture.nativeElement.querySelector('[aria-label="Tools per page"]') as HTMLSelectElement;
    expect(pageSize.value).toBe('20');

    pageSize.value = '10';
    pageSize.dispatchEvent(new Event('change'));
    const sizedTen = expectToolRequest((req) => req.params.get('pageSize') === '10');
    sizedTen.flush(pageResponse(tools, 1, 101, 11, 10));
    await fixture.whenStable();
    fixture.detectChanges();
    expect(component.pageSize).toBe(10);
    expect(pageSize.value).toBe('10');

    pageSize.value = '20';
    pageSize.dispatchEvent(new Event('change'));
    const restoredTwenty = expectToolRequest((req) => req.params.get('pageSize') === '20');
    restoredTwenty.flush(pageResponse(tools, 1, 101, 6, 20));
    await fixture.whenStable();
    fixture.detectChanges();
    expect(component.pageSize).toBe(20);
    expect(pageSize.value).toBe('20');

    pageSize.value = '100';
    pageSize.dispatchEvent(new Event('change'));
    const resized = expectToolRequest((req) => req.params.get('pageSize') === '100');
    expect(resized.request.params.get('page')).toBe('1');
    expect(resized.request.params.get('categoryId')).toBe('2');
    resized.flush(pageResponse(tools, 1, 101, 2, 100));
    await fixture.whenStable();
    expect(component.pageSize).toBe(100);
    expect(component.totalPages).toBe(2);
  });

  it('shows a retry action after a list error', async () => {
    expectCategoryRequest().flush(categories);
    expectToolRequest().flush({ title: 'Unavailable' }, { status: 503, statusText: 'Unavailable' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('AI tools could not be loaded.');

    (fixture.nativeElement.querySelector('.list-state button') as HTMLButtonElement).click();
    const retry = expectToolRequest();
    retry.flush(pageResponse());
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Word Helper');
  });

  it('shows an empty-result state for a successful zero-result response', async () => {
    await loadCategoriesAndTools(pageResponse([], 1, 0, 0));
    expect(component.totalCount).toBe(0);
    expect(fixture.nativeElement.textContent).toContain('No AI tools found.');
    expect(fixture.nativeElement.querySelector('.pagination')).toBeNull();
  });

  it('cancels an older in-flight query when a newer search is submitted', async () => {
    expectCategoryRequest().flush(categories);
    const oldRequest = expectToolRequest();
    const search = fixture.nativeElement.querySelector('#tool-search') as HTMLInputElement;
    search.value = 'new query';
    search.dispatchEvent(new Event('input'));
    expect(oldRequest.cancelled).toBe(true);

    await new Promise((resolve) => setTimeout(resolve, 320));
    const latest = expectToolRequest((req) => req.params.get('search') === 'new query');
    latest.flush(pageResponse());
    await fixture.whenStable();
  });

  it('keeps category error and empty states separate from tool-list results', async () => {
    expectCategoryRequest().flush({ title: 'Unavailable' }, { status: 503, statusText: 'Unavailable' });
    expectToolRequest().flush(pageResponse([], 1, 0, 0));
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Categories could not be loaded.');
    expect(fixture.nativeElement.textContent).toContain('No AI tools found.');
  });
});
