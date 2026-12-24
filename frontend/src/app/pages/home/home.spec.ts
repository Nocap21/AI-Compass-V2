import { DOCUMENT } from '@angular/common';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { computed, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { AuthService } from '../../auth/auth.service';
import type { AuthenticatedUser } from '../../auth/auth.models';
import type { ToolListItem } from '../../models/tool-list-item';
import type { ToolMatchResponse } from '../../models/tool-match';
import { Home } from './home';

class MockAuthService {
  private readonly token = signal<string | null>(null);
  readonly currentUser = signal<AuthenticatedUser | null>(null);
  readonly isAuthenticated = computed(() => this.token() !== null && this.currentUser() !== null);

  signIn(userId: string): void {
    this.token.set(`token-${userId}`);
    this.currentUser.set({ id: userId, email: `${userId}@example.test`, roles: ['User'], fullName: 'User' });
  }
}

const SIX_FEATURED_TOOLS: ToolListItem[] = [
  {
    id: 10,
    name: 'ChatGPT',
    slug: 'chatgpt',
    shortDescription: 'Conversational AI assistant for writing and coding.',
    officialUrl: 'https://chatgpt.com/',
    logoUrl: 'https://example.test/chatgpt.png',
    category: { id: 6, name: 'Writing & Editing', slug: 'writing-editing', description: null },
    createdAt: '2026-12-24T00:00:00Z',
  },
  {
    id: 12,
    name: 'Claude',
    slug: 'claude',
    shortDescription: 'Thoughtful AI assistant by Anthropic.',
    officialUrl: 'https://claude.ai/',
    logoUrl: 'https://example.test/claude.png',
    category: { id: 6, name: 'Writing & Editing', slug: 'writing-editing', description: null },
    createdAt: '2026-12-24T00:00:00Z',
  },
  {
    id: 8,
    name: 'GitHub Copilot',
    slug: 'github',
    shortDescription: 'AI coding assistant in your editor and workflow.',
    officialUrl: 'https://github.com/features/copilot',
    logoUrl: 'https://example.test/copilot.png',
    category: { id: 5, name: 'Coding Assistants', slug: 'coding-assistants', description: null },
    createdAt: '2026-12-24T00:00:00Z',
  },
  {
    id: 13,
    name: 'Google Gemini',
    slug: 'google-gemini',
    shortDescription: 'Multimodal AI assistant by Google.',
    officialUrl: 'https://gemini.google.com/',
    logoUrl: 'https://example.test/gemini.png',
    category: { id: 6, name: 'Writing & Editing', slug: 'writing-editing', description: null },
    createdAt: '2026-12-24T00:00:00Z',
  },
  {
    id: 11,
    name: 'Midjourney',
    slug: 'midjourney',
    shortDescription: 'AI image generation tool for visual creation.',
    officialUrl: 'https://www.midjourney.com/',
    logoUrl: null,
    category: { id: 7, name: 'Image Generation', slug: 'image-generation', description: null },
    createdAt: '2026-12-24T00:00:00Z',
  },
  {
    id: 9,
    name: 'Perplexity AI',
    slug: 'perplexity-ai',
    shortDescription: 'AI research and cited search engine.',
    officialUrl: 'https://www.perplexity.ai/',
    logoUrl: 'https://example.test/perplexity.png',
    category: { id: 8, name: 'Research & Search', slug: 'research-search', description: null },
    createdAt: '2026-12-24T00:00:00Z',
  },
];

describe('Home', () => {
  let mockAuth: MockAuthService;
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    mockAuth = new MockAuthService();
    await TestBed.configureTestingModule({
      imports: [Home],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: mockAuth },
      ],
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    TestBed.resetTestingModule();
  });

  function flushPublicTools(items: ToolListItem[] = SIX_FEATURED_TOOLS): void {
    const req = httpMock.expectOne('/api/tools?page=1&pageSize=100&sortBy=name&sortDirection=asc');
    req.flush({
      items,
      page: 1,
      pageSize: 100,
      totalCount: items.length,
      totalPages: 1,
    });
  }

  it('displays public Recommended for You with all six featured tools and omits personalized-recommendations when anonymous', async () => {
    const fixture = TestBed.createComponent(Home);
    fixture.detectChanges();

    flushPublicTools(SIX_FEATURED_TOOLS);
    await fixture.whenStable();
    fixture.detectChanges();

    const root = fixture.nativeElement as HTMLElement;
    const publicSection = root.querySelector('#recommended-for-you');

    expect(publicSection).not.toBeNull();
    expect(root.querySelector('#personalized-recommendations')).toBeNull();
    expect(root.textContent).not.toContain('PERSONALIZED PICKS');
    expect(root.textContent).not.toContain('Tailored to Your Interests');
    expect(root.textContent).not.toContain('No published AI tools match your current interests yet.');

    expect(publicSection!.textContent).toContain('Recommended for You');
    const viewAll = publicSection!.querySelector('.view-all-link') as HTMLAnchorElement;
    expect(viewAll).not.toBeNull();
    expect(viewAll.textContent).toContain('View All Tools');
    expect(viewAll.getAttribute('href')).toBe('/ai-tools');

    const featuredCards = Array.from(publicSection!.querySelectorAll('.featured-card')) as HTMLAnchorElement[];
    expect(featuredCards.length).toBe(6);
    expect(featuredCards.map((card) => card.querySelector('h3')?.textContent?.trim())).toEqual([
      'ChatGPT',
      'Claude',
      'Google Gemini',
      'Perplexity AI',
      'GitHub Copilot',
      'Midjourney',
    ]);
    expect(featuredCards.map((card) => card.getAttribute('href'))).toEqual([
      '/ai-tools/chatgpt',
      '/ai-tools/claude',
      '/ai-tools/google-gemini',
      '/ai-tools/perplexity-ai',
      '/ai-tools/github',
      '/ai-tools/midjourney',
    ]);

    expect(featuredCards[0].querySelector('img.rec-logo')?.getAttribute('src')).toBe('https://example.test/chatgpt.png');
    expect(featuredCards[4].querySelector('.rec-category')?.textContent?.trim()).toBe('Coding Assistants');
    expect(featuredCards[5].querySelector('.rec-mark')?.textContent?.trim()).toBe('M');

    // Broken external logo falls back to initial icon mark.
    featuredCards[0].querySelector('img.rec-logo')!.dispatchEvent(new Event('error'));
    fixture.detectChanges();
    expect(featuredCards[0].querySelector('img.rec-logo')).toBeNull();
    expect(featuredCards[0].querySelector('.rec-mark')?.textContent?.trim()).toBe('C');

    const footer = root.querySelector('footer.home-footer');
    expect(footer).not.toBeNull();
    expect(footer!.querySelector('.footer-brand app-brand-logo svg.brand-emblem')).not.toBeNull();
    expect(footer!.textContent).toContain('AI Compass');
    expect(footer!.textContent).not.toContain('V2');
    expect(footer!.textContent).not.toContain('✦');
    expect(footer!.textContent).toContain('Discover, compare and find the right AI tools for your needs.');
    expect(footer!.textContent).toContain('© 2026 AI Compass. All rights reserved.');
    expect(footer!.textContent).toContain('Made for AI explorers.');
    expect(footer!.querySelectorAll('a').length).toBe(0);
  });

  it('retries loading public featured tools after a catalog error', async () => {
    const fixture = TestBed.createComponent(Home);
    fixture.detectChanges();

    httpMock
      .expectOne('/api/tools?page=1&pageSize=100&sortBy=name&sortDirection=asc')
      .flush({ title: 'Unavailable' }, { status: 503, statusText: 'Service Unavailable' });
    await fixture.whenStable();
    fixture.detectChanges();

    const publicSection = fixture.nativeElement.querySelector('#recommended-for-you') as HTMLElement;
    expect(publicSection.textContent).toContain('Recommended tools could not be loaded right now.');
    (publicSection.querySelector('button.primary-button') as HTMLButtonElement).click();

    flushPublicTools(SIX_FEATURED_TOOLS.slice(0, 2));
    await fixture.whenStable();
    fixture.detectChanges();

    expect(publicSection.querySelectorAll('.featured-card').length).toBe(2);
  });

  it('displays public Recommended for You and omits personalized-recommendations when authenticated', async () => {
    mockAuth.signIn('user-1');
    const fixture = TestBed.createComponent(Home);
    fixture.detectChanges();

    flushPublicTools();
    await fixture.whenStable();
    fixture.detectChanges();

    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelectorAll('#recommended-for-you .featured-card').length).toBe(6);
    expect(root.querySelector('footer.home-footer')).not.toBeNull();
    expect(root.querySelector('#personalized-recommendations')).toBeNull();
    expect(root.textContent).not.toContain('PERSONALIZED PICKS');
    expect(root.textContent).not.toContain('Tailored to Your Interests');
    expect(root.textContent).not.toContain('No published AI tools match your current interests yet.');
    httpMock.expectNone('/api/preferences');
    httpMock.expectNone('/api/recommendations');
  });

  it('navigates to /ai-tools and resets scroll to top when View All Tools is clicked', async () => {
    const fixture = TestBed.createComponent(Home);
    fixture.detectChanges();
    flushPublicTools();
    await fixture.whenStable();
    fixture.detectChanges();

    const router = TestBed.inject(Router);
    const navigateSpy = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    const doc = TestBed.inject(DOCUMENT);
    const win = doc.defaultView!;
    const scrollToSpy = vi.spyOn(win, 'scrollTo').mockImplementation(() => {});
    doc.documentElement.scrollTop = 900;

    const viewAll = fixture.nativeElement.querySelector('.view-all-link') as HTMLAnchorElement;
    viewAll.click();
    await fixture.whenStable();
    await new Promise((resolve) => setTimeout(resolve, 25));

    expect(navigateSpy).toHaveBeenCalledWith(['/ai-tools']);
    expect(scrollToSpy).toHaveBeenCalledWith({ top: 0, left: 0, behavior: 'instant' });
    expect(doc.documentElement.scrollTop).toBe(0);
    scrollToSpy.mockRestore();
  });

  it('renders Find the Right AI Tool for Me between hero and Recommended for You with initial empty state', async () => {
    const fixture = TestBed.createComponent(Home);
    fixture.detectChanges();
    flushPublicTools();
    await fixture.whenStable();
    fixture.detectChanges();

    const root = fixture.nativeElement as HTMLElement;
    const sections = Array.from(root.querySelectorAll('.home-page > section'));
    expect(sections.length).toBeGreaterThanOrEqual(3);
    expect(sections[0].classList.contains('hero')).toBe(true);
    expect(sections[1].id).toBe('find-right-tool');
    expect(sections[2].id).toBe('recommended-for-you');

    const finder = sections[1];
    expect(finder.textContent).toContain('Find the Right AI Tool for Me');
    const textarea = finder.querySelector('#tool-match-query') as HTMLTextAreaElement;
    expect(textarea.value).toBe('');
    expect(textarea.maxLength).toBe(500);
    expect(finder.querySelector('.finder-counter')?.textContent?.trim()).toBe('0 / 500');
    const submitBtn = finder.querySelector('.finder-submit') as HTMLButtonElement;
    expect(submitBtn.disabled).toBe(true);
    expect(finder.querySelector('.finder-results-grid')).toBeNull();
  });

  it('validates trimmed minimum length and character counter without sending invalid requests', async () => {
    const fixture = TestBed.createComponent(Home);
    fixture.detectChanges();
    flushPublicTools();
    await fixture.whenStable();
    fixture.detectChanges();

    const root = fixture.nativeElement as HTMLElement;
    const textarea = root.querySelector('#tool-match-query') as HTMLTextAreaElement;
    const submitBtn = root.querySelector('.finder-submit') as HTMLButtonElement;
    const form = root.querySelector('.finder-form') as HTMLFormElement;

    textarea.value = '  ab  ';
    textarea.dispatchEvent(new Event('input'));
    textarea.dispatchEvent(new Event('blur'));
    fixture.detectChanges();

    expect(root.querySelector('.finder-counter')?.textContent?.trim()).toBe('6 / 500');
    expect(submitBtn.disabled).toBe(true);
    expect(root.querySelector('#tool-match-error')?.textContent).toContain('at least 3 characters');

    form.dispatchEvent(new Event('submit'));
    fixture.detectChanges();
    httpMock.expectNone('/api/tools/match');
  });

  it('submits trimmed query anonymously, prevents duplicate requests while loading, and renders matched tools', async () => {
    const fixture = TestBed.createComponent(Home);
    fixture.detectChanges();
    flushPublicTools();
    await fixture.whenStable();
    fixture.detectChanges();

    const root = fixture.nativeElement as HTMLElement;
    const textarea = root.querySelector('#tool-match-query') as HTMLTextAreaElement;
    const form = root.querySelector('.finder-form') as HTMLFormElement;
    const submitBtn = root.querySelector('.finder-submit') as HTMLButtonElement;

    textarea.value = '  I need an AI tool to write professional emails and summarize documents.  ';
    textarea.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(submitBtn.disabled).toBe(false);

    form.dispatchEvent(new Event('submit'));
    fixture.detectChanges();

    expect(submitBtn.disabled).toBe(true);
    expect(root.querySelector('.finder-state')?.textContent).toContain('Finding the best matching AI tools');

    // Duplicate submit while loading must not issue a second HTTP call.
    form.dispatchEvent(new Event('submit'));
    fixture.detectChanges();

    const req = httpMock.expectOne('/api/tools/match');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({
      query: 'I need an AI tool to write professional emails and summarize documents.',
    });
    expect(req.request.headers.has('Authorization')).toBe(false);

    const mockResponse: ToolMatchResponse = {
      query: 'I need an AI tool to write professional emails and summarize documents.',
      items: [
        {
          id: 21,
          name: 'CompassWriter',
          slug: 'compass-writer',
          shortDescription: 'Draft professional emails and summarize documents.',
          officialUrl: 'https://compass-writer.example.test/',
          logoUrl: 'https://example.test/compass-writer.png',
          category: { id: 6, name: 'Writing & Editing', slug: 'writing-editing', description: null },
          matchedUseCases: ['Writing', 'Productivity'],
          matchReasons: [
            'Matches use cases: Writing, Productivity',
            'Category: Writing & Editing',
            'Description highlights: emails, summarize, documents',
          ],
        },
        {
          id: 22,
          name: 'BriefNote',
          slug: 'brief-note',
          shortDescription: 'Summarize long PDFs and articles.',
          officialUrl: 'https://brief-note.example.test/',
          logoUrl: null,
          category: null,
          matchedUseCases: [],
          matchReasons: ['Description highlights: summarize'],
        },
      ],
    };

    req.flush(mockResponse);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(submitBtn.disabled).toBe(false);
    const cards = Array.from(root.querySelectorAll('.finder-result-card'));
    expect(cards.length).toBe(2);

    expect(cards[0].querySelector('h3')?.textContent?.trim()).toBe('CompassWriter');
    expect(cards[0].querySelector('.rec-category')?.textContent?.trim()).toBe('Writing & Editing');
    expect(cards[0].querySelector('img.rec-logo')?.getAttribute('src')).toBe('https://example.test/compass-writer.png');
    expect(Array.from(cards[0].querySelectorAll('.finder-use-cases li')).map((li) => li.textContent?.trim())).toEqual([
      'Writing',
      'Productivity',
    ]);
    expect(cards[0].querySelector('.finder-reasons')?.textContent).toContain('Matches use cases: Writing, Productivity');

    const detailsLink = cards[0].querySelector('.rec-details-cue') as HTMLAnchorElement;
    expect(detailsLink.getAttribute('href')).toBe('/ai-tools/compass-writer');
    const visitLink = cards[0].querySelector('.finder-visit-link') as HTMLAnchorElement;
    expect(visitLink.getAttribute('href')).toBe('https://compass-writer.example.test/');
    expect(visitLink.getAttribute('target')).toBe('_blank');
    expect(visitLink.getAttribute('rel')).toBe('noopener noreferrer');

    expect(cards[1].querySelector('.rec-mark')?.textContent?.trim()).toBe('B');
    expect(cards[1].querySelector('.rec-category')?.textContent?.trim()).toBe('Uncategorized');
    expect(cards[1].querySelector('.finder-use-cases')).toBeNull();
  });

  it('shows empty state when no tools qualify and replaces previous results on new search', async () => {
    const fixture = TestBed.createComponent(Home);
    fixture.detectChanges();
    flushPublicTools();
    await fixture.whenStable();
    fixture.detectChanges();

    const root = fixture.nativeElement as HTMLElement;
    const textarea = root.querySelector('#tool-match-query') as HTMLTextAreaElement;
    const form = root.querySelector('.finder-form') as HTMLFormElement;

    // First search returns 1 tool.
    textarea.value = 'write emails';
    textarea.dispatchEvent(new Event('input'));
    form.dispatchEvent(new Event('submit'));
    httpMock.expectOne('/api/tools/match').flush({
      query: 'write emails',
      items: [
        {
          id: 30,
          name: 'MailPro',
          slug: 'mail-pro',
          shortDescription: 'Write clear emails.',
          officialUrl: 'https://mailpro.example.test/',
          logoUrl: null,
          category: null,
          matchedUseCases: [],
          matchReasons: ['Description highlights: emails'],
        },
      ],
    });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(root.querySelectorAll('.finder-result-card').length).toBe(1);

    // Second search returns 0 tools -> replaces previous card with empty state.
    textarea.value = 'quantum underwater basket weaving';
    textarea.dispatchEvent(new Event('input'));
    form.dispatchEvent(new Event('submit'));
    httpMock.expectOne('/api/tools/match').flush({
      query: 'quantum underwater basket weaving',
      items: [],
    });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(root.querySelectorAll('.finder-result-card').length).toBe(0);
    expect(root.querySelector('.finder-state')?.textContent).toContain('No published AI tools closely matched your description');
  });

  it('displays error state and retries the last submitted match query', async () => {
    const fixture = TestBed.createComponent(Home);
    fixture.detectChanges();
    flushPublicTools();
    await fixture.whenStable();
    fixture.detectChanges();

    const root = fixture.nativeElement as HTMLElement;
    const textarea = root.querySelector('#tool-match-query') as HTMLTextAreaElement;
    const form = root.querySelector('.finder-form') as HTMLFormElement;

    textarea.value = 'summarize pdf documents';
    textarea.dispatchEvent(new Event('input'));
    form.dispatchEvent(new Event('submit'));

    httpMock
      .expectOne('/api/tools/match')
      .flush({ title: 'Service Unavailable' }, { status: 503, statusText: 'Service Unavailable' });
    await fixture.whenStable();
    fixture.detectChanges();

    const errorBox = root.querySelector('.finder-state[role="alert"]') as HTMLElement;
    expect(errorBox).not.toBeNull();
    expect(errorBox.textContent).toContain('Matching tools could not be loaded right now');

    (errorBox.querySelector('button.primary-button') as HTMLButtonElement).click();
    const retryReq = httpMock.expectOne('/api/tools/match');
    expect(retryReq.request.body).toEqual({ query: 'summarize pdf documents' });
    retryReq.flush({
      query: 'summarize pdf documents',
      items: [
        {
          id: 40,
          name: 'DocBrief',
          slug: 'doc-brief',
          shortDescription: 'Summarize PDF documents fast.',
          officialUrl: 'https://docbrief.example.test/',
          logoUrl: null,
          category: null,
          matchedUseCases: ['Research'],
          matchReasons: ['Matches use case: Research'],
        },
      ],
    });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(root.querySelector('.finder-state[role="alert"]')).toBeNull();
    expect(root.querySelectorAll('.finder-result-card').length).toBe(1);
    expect(root.querySelector('.finder-result-card h3')?.textContent?.trim()).toBe('DocBrief');
  });
});
