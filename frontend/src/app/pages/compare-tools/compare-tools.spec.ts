import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { API_BASE_URL } from '../../config/api.config';
import type { PagedResponse } from '../../models/paged-response';
import type { ToolDetail } from '../../models/tool-detail';
import type { ToolListItem } from '../../models/tool-list-item';
import { CompareTools } from './compare-tools';

describe('CompareTools', () => {
  let fixture: ComponentFixture<CompareTools>;
  let httpTestingController: HttpTestingController;

  const writingCategory = { id: 1, name: 'Writing', slug: 'writing', description: null };

  const catalogPageOneTools: ToolListItem[] = [
    {
      id: 2,
      name: 'Beta Coder',
      slug: 'beta-coder',
      shortDescription: 'Coding helper.',
      officialUrl: 'https://example.test/beta',
      logoUrl: 'https://example.test/beta.svg',
      category: null,
      createdAt: '2026-01-02T00:00:00+00:00',
    },
    {
      id: 1,
      name: 'Alpha Writer',
      slug: 'alpha-writer',
      shortDescription: 'Writing helper.',
      officialUrl: 'https://example.test/alpha',
      logoUrl: null,
      category: writingCategory,
      createdAt: '2026-01-01T00:00:00+00:00',
    },
  ];

  const alphaDetail: ToolDetail = {
    id: 1,
    name: 'Alpha Writer',
    slug: 'alpha-writer',
    shortDescription: 'Writing helper.',
    description: 'Detailed writing assistant overview.',
    officialUrl: 'https://example.test/alpha',
    logoUrl: null,
    category: writingCategory,
  };

  const betaDetail: ToolDetail = {
    id: 2,
    name: 'Beta Coder',
    slug: 'beta-coder',
    shortDescription: 'Coding helper.',
    description: null,
    officialUrl: 'https://example.test/beta',
    logoUrl: 'https://example.test/beta.svg',
    category: null,
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [CompareTools],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    httpTestingController = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpTestingController.verify();
  });

  function render(): ComponentFixture<CompareTools> {
    fixture = TestBed.createComponent(CompareTools);
    fixture.detectChanges();
    return fixture;
  }

  function expectToolsPage(page: number) {
    return httpTestingController.expectOne(
      `${API_BASE_URL}/tools?page=${page}&pageSize=100&sortBy=name&sortDirection=asc`,
    );
  }

  function expectToolDetail(slug: string) {
    return httpTestingController.expectOne(`${API_BASE_URL}/tools/${encodeURIComponent(slug)}`);
  }

  function paged(
    items: ToolListItem[],
    page = 1,
    totalCount = items.length,
    totalPages = 1,
  ): PagedResponse<ToolListItem> {
    return { items, page, pageSize: 100, totalCount, totalPages };
  }

  it('renders the required heading and description and shows catalog loading state', () => {
    const page = render();
    expect(page.nativeElement.querySelector('h1')?.textContent?.trim()).toBe('Compare AI Tools');
    expect(page.nativeElement.textContent).toContain(
      'Select any two AI tools to compare their categories, descriptions, official websites, and publication status side by side.',
    );
    expect(page.nativeElement.textContent).not.toContain('rating, price, platforms');
    expect(page.nativeElement.textContent).toContain('Loading published AI tools');

    expectToolsPage(1).flush(paged(catalogPageOneTools));
  });

  it('fetches all catalog pages when totalPages > 1 and sorts selector options by name ascending', async () => {
    const page = render();
    const firstBatch = Array.from({ length: 100 }, (_, index) => ({
      ...catalogPageOneTools[0],
      id: index + 10,
      name: `Tool ${String(index + 1).padStart(3, '0')}`,
      slug: `tool-${index + 1}`,
    }));
    const secondBatch: ToolListItem[] = [
      {
        ...catalogPageOneTools[1],
        id: 201,
        name: 'Aardvark AI',
        slug: 'aardvark-ai',
      },
      {
        ...catalogPageOneTools[0],
        id: 202,
        name: 'Zenith AI',
        slug: 'zenith-ai',
      },
    ];

    expectToolsPage(1).flush(paged(firstBatch, 1, 102, 2));
    expectToolsPage(2).flush(paged(secondBatch, 2, 102, 2));
    await page.whenStable();
    page.detectChanges();

    const firstSelect = page.nativeElement.querySelector('#first-tool-select') as HTMLSelectElement;
    const secondSelect = page.nativeElement.querySelector('#second-tool-select') as HTMLSelectElement;
    const optionTexts = Array.from(firstSelect.options)
      .slice(1)
      .map((option) => option.textContent?.trim());

    expect(optionTexts.length).toBe(102);
    expect(optionTexts[0]).toBe('Aardvark AI');
    expect(optionTexts[optionTexts.length - 1]).toBe('Zenith AI');
    expect(secondSelect.options.length).toBe(103);
  });

  it('prevents selecting the same tool in both selectors and enables Compare only for two different tools', async () => {
    const page = render();
    expectToolsPage(1).flush(paged(catalogPageOneTools));
    await page.whenStable();
    page.detectChanges();

    const firstSelect = page.nativeElement.querySelector('#first-tool-select') as HTMLSelectElement;
    const secondSelect = page.nativeElement.querySelector('#second-tool-select') as HTMLSelectElement;
    const compareButton = page.nativeElement.querySelector('.compare-submit') as HTMLButtonElement;

    expect(compareButton.disabled).toBe(true);

    firstSelect.value = 'alpha-writer';
    firstSelect.dispatchEvent(new Event('change'));
    page.detectChanges();

    expect(compareButton.disabled).toBe(true);
    const matchingOptionInSecond = Array.from(secondSelect.options).find(
      (option) => option.value === 'alpha-writer',
    );
    expect(matchingOptionInSecond?.disabled).toBe(true);

    // Guard against programmatic duplicate selection as well.
    secondSelect.value = 'alpha-writer';
    secondSelect.dispatchEvent(new Event('change'));
    page.detectChanges();

    expect(page.componentInstance.secondToolSlug()).toBe('');
    expect(compareButton.disabled).toBe(true);
    expect(page.nativeElement.textContent).toContain('different from the first selection');

    secondSelect.value = 'beta-coder';
    secondSelect.dispatchEvent(new Event('change'));
    page.detectChanges();

    expect(compareButton.disabled).toBe(false);
  });

  it('fetches both selected tool details on Compare and renders side-by-side API fields', async () => {
    const page = render();
    expectToolsPage(1).flush(paged(catalogPageOneTools));
    await page.whenStable();
    page.detectChanges();

    const firstSelect = page.nativeElement.querySelector('#first-tool-select') as HTMLSelectElement;
    const secondSelect = page.nativeElement.querySelector('#second-tool-select') as HTMLSelectElement;
    const compareButton = page.nativeElement.querySelector('.compare-submit') as HTMLButtonElement;

    firstSelect.value = 'alpha-writer';
    firstSelect.dispatchEvent(new Event('change'));
    secondSelect.value = 'beta-coder';
    secondSelect.dispatchEvent(new Event('change'));
    page.detectChanges();

    compareButton.click();
    page.detectChanges();
    expect(page.nativeElement.textContent).toContain('Loading tool comparison');

    expectToolDetail('alpha-writer').flush(alphaDetail);
    expectToolDetail('beta-coder').flush(betaDetail);
    await page.whenStable();
    page.detectChanges();

    const headers = page.nativeElement.querySelectorAll('thead th');
    expect(headers.length).toBe(3);
    expect(page.nativeElement.textContent).toContain('Alpha Writer');
    expect(page.nativeElement.textContent).toContain('Beta Coder');
    expect(page.nativeElement.textContent).toContain('Writing');
    expect(page.nativeElement.textContent).toContain('Detailed writing assistant overview.');
    expect(page.nativeElement.textContent).toContain('Not provided');
    expect(page.nativeElement.textContent).toContain('Published');
    expect(page.nativeElement.querySelector('.tool-logo')?.getAttribute('src')).toBe(betaDetail.logoUrl);
    expect(page.nativeElement.querySelector('.tool-mark')?.textContent?.trim()).toBe('A');

    const officialLinks = page.nativeElement.querySelectorAll('tbody td a') as NodeListOf<HTMLAnchorElement>;
    expect(officialLinks.length).toBe(2);
    expect(officialLinks[0].href).toBe(alphaDetail.officialUrl);
    expect(officialLinks[0].target).toBe('_blank');
    expect(officialLinks[0].rel).toBe('noopener noreferrer');
  });

  it('shows empty state when no published tools exist', async () => {
    const page = render();
    expectToolsPage(1).flush(paged([], 1, 0, 0));
    await page.whenStable();
    page.detectChanges();

    expect(page.nativeElement.textContent).toContain('No published AI tools available');
    expect(page.nativeElement.querySelector('#first-tool-select')).toBeNull();
  });

  it('shows catalog error state and reloads on retry', async () => {
    const page = render();
    expectToolsPage(1).flush({ title: 'Unavailable' }, { status: 503, statusText: 'Service Unavailable' });
    await page.whenStable();
    page.detectChanges();

    expect(page.nativeElement.textContent).toContain('Published AI tools could not be loaded right now.');
    (page.nativeElement.querySelector('.state-panel button') as HTMLButtonElement).click();
    expectToolsPage(1).flush(paged(catalogPageOneTools));
    await page.whenStable();
    page.detectChanges();

    expect(page.nativeElement.querySelector('#first-tool-select')).not.toBeNull();
  });

  it('shows unavailable state when either selected tool becomes unpublished (404) and allows choosing again', async () => {
    const page = render();
    expectToolsPage(1).flush(paged(catalogPageOneTools));
    await page.whenStable();
    page.detectChanges();

    const firstSelect = page.nativeElement.querySelector('#first-tool-select') as HTMLSelectElement;
    const secondSelect = page.nativeElement.querySelector('#second-tool-select') as HTMLSelectElement;
    firstSelect.value = 'alpha-writer';
    firstSelect.dispatchEvent(new Event('change'));
    secondSelect.value = 'beta-coder';
    secondSelect.dispatchEvent(new Event('change'));
    page.detectChanges();

    (page.nativeElement.querySelector('.compare-submit') as HTMLButtonElement).click();
    expectToolDetail('alpha-writer').flush(alphaDetail);
    expectToolDetail('beta-coder').flush({ title: 'Not Found' }, { status: 404, statusText: 'Not Found' });
    await page.whenStable();
    page.detectChanges();

    expect(page.nativeElement.textContent).toContain('Selected tool unavailable');
    expect(page.nativeElement.textContent).toContain('Beta Coder');
    expect(page.nativeElement.querySelector('table')).toBeNull();

    (page.nativeElement.querySelector('.unavailable-state button') as HTMLButtonElement).click();
    expectToolsPage(1).flush(paged([catalogPageOneTools[1]]));
    await page.whenStable();
    page.detectChanges();

    expect(page.componentInstance.firstToolSlug()).toBe('');
    expect(page.componentInstance.secondToolSlug()).toBe('');
    expect(page.nativeElement.querySelector('.unavailable-state')).toBeNull();
  });

  it('shows comparison error state and retries fetching both tools', async () => {
    const page = render();
    expectToolsPage(1).flush(paged(catalogPageOneTools));
    await page.whenStable();
    page.detectChanges();

    const firstSelect = page.nativeElement.querySelector('#first-tool-select') as HTMLSelectElement;
    const secondSelect = page.nativeElement.querySelector('#second-tool-select') as HTMLSelectElement;
    firstSelect.value = 'alpha-writer';
    firstSelect.dispatchEvent(new Event('change'));
    secondSelect.value = 'beta-coder';
    secondSelect.dispatchEvent(new Event('change'));
    page.detectChanges();

    (page.nativeElement.querySelector('.compare-submit') as HTMLButtonElement).click();
    expectToolDetail('alpha-writer').flush(alphaDetail);
    expectToolDetail('beta-coder').flush({ title: 'Unavailable' }, { status: 503, statusText: 'Service Unavailable' });
    await page.whenStable();
    page.detectChanges();

    expect(page.nativeElement.textContent).toContain('Tool comparison could not be loaded right now.');
    (page.nativeElement.querySelector('.state-panel button') as HTMLButtonElement).click();
    expectToolDetail('alpha-writer').flush(alphaDetail);
    expectToolDetail('beta-coder').flush(betaDetail);
    await page.whenStable();
    page.detectChanges();

    expect(page.nativeElement.querySelector('table')).not.toBeNull();
  });
});
