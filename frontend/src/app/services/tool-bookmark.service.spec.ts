import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { computed, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AuthService } from '../auth/auth.service';
import type { AuthenticatedUser } from '../auth/auth.models';
import type { BookmarkItem } from '../models/bookmark';
import { ToolBookmarkService } from './tool-bookmark.service';

class MockAuthService {
  private readonly token = signal<string | null>(null);
  readonly currentUser = signal<AuthenticatedUser | null>(null);
  readonly isAuthenticated = computed(() => this.token() !== null && this.currentUser() !== null);

  signIn(userId: string, email: string): void {
    this.token.set(`token-${userId}`);
    this.currentUser.set({ id: userId, email, roles: ['User'], fullName: 'Test User' });
  }

  signOut(): void {
    this.token.set(null);
    this.currentUser.set(null);
  }
}

function makeBookmark(slug: string, name = slug): BookmarkItem {
  return {
    id: 1,
    name,
    slug,
    shortDescription: 'Summary',
    officialUrl: `https://example.test/${slug}`,
    logoUrl: null,
    category: null,
    createdAt: '2026-12-01T00:00:00Z',
    bookmarkedAt: '2026-12-22T00:00:00Z',
  };
}

describe('ToolBookmarkService', () => {
  let mockAuth: MockAuthService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    localStorage.removeItem(ToolBookmarkService.storageKey);
    mockAuth = new MockAuthService();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: mockAuth },
      ],
    });
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    localStorage.removeItem(ToolBookmarkService.storageKey);
    TestBed.resetTestingModule();
  });

  function createService(): ToolBookmarkService {
    return TestBed.inject(ToolBookmarkService);
  }

  it('adds unique slugs and persists only the slug array when anonymous', () => {
    const service = createService();
    expect(service.add('word-helper')).toBe('added');
    expect(service.add('word-helper')).toBe('duplicate');
    expect(service.add('  ')).toBe('invalid');
    expect(service.getBookmarkedSlugs()).toEqual(['word-helper']);
    expect(localStorage.getItem(ToolBookmarkService.storageKey)).toBe(JSON.stringify(['word-helper']));
    expect(service.count()).toBe(1);
  });

  it('toggles a bookmark on and off when anonymous', () => {
    const service = createService();
    expect(service.toggle('word-helper')).toBe(true);
    expect(service.isBookmarked('word-helper')).toBe(true);
    expect(service.toggle('word-helper')).toBe(false);
    expect(service.isBookmarked('word-helper')).toBe(false);
  });

  it('supports an unlimited number of unique anonymous bookmarks', () => {
    const service = createService();
    for (let index = 0; index < 125; index += 1) {
      expect(service.add(`tool-${index}`)).toBe('added');
    }
    expect(service.count()).toBe(125);
  });

  it('removes one bookmark and clears all bookmarks when anonymous', () => {
    const service = createService();
    service.add('word-helper');
    service.add('code-helper');
    service.remove('word-helper');
    expect(service.getBookmarkedSlugs()).toEqual(['code-helper']);

    service.clear();
    expect(service.getBookmarkedSlugs()).toEqual([]);
    expect(localStorage.getItem(ToolBookmarkService.storageKey)).toBe('[]');
  });

  it('restores anonymous bookmarks after service recreation', () => {
    const original = createService();
    original.add('word-helper');
    original.add('code-helper');

    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: new MockAuthService() },
      ],
    });
    httpMock = TestBed.inject(HttpTestingController);
    expect(TestBed.inject(ToolBookmarkService).getBookmarkedSlugs()).toEqual(['word-helper', 'code-helper']);
  });

  it('handles malformed data and removes duplicate or invalid stored entries', () => {
    localStorage.setItem(ToolBookmarkService.storageKey, '{invalid json');
    expect(createService().getBookmarkedSlugs()).toEqual([]);

    TestBed.resetTestingModule();
    localStorage.setItem(ToolBookmarkService.storageKey, JSON.stringify([
      'word-helper', 'word-helper', null, 4, '', '  code-helper  ',
    ]));
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: new MockAuthService() },
      ],
    });
    httpMock = TestBed.inject(HttpTestingController);
    expect(TestBed.inject(ToolBookmarkService).getBookmarkedSlugs()).toEqual(['word-helper', 'code-helper']);
  });

  it('remains usable when localStorage reads and writes fail', () => {
    const getItem = vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new Error('Storage unavailable');
    });
    expect(createService().getBookmarkedSlugs()).toEqual([]);
    getItem.mockRestore();

    const setItem = vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('Storage unavailable');
    });
    try {
      const service = createService();
      expect(service.add('word-helper')).toBe('added');
      expect(service.isBookmarked('word-helper')).toBe(true);
    } finally {
      setItem.mockRestore();
    }
  });

  it('migrates anonymous bookmarks on login and clears localStorage only after server confirmation', async () => {
    localStorage.setItem(ToolBookmarkService.storageKey, JSON.stringify(['alpha', 'beta']));
    const service = createService();

    mockAuth.signIn('user-1', 'user1@example.test');
    TestBed.flushEffects();

    const importReq = httpMock.expectOne('/api/bookmarks/import');
    expect(importReq.request.method).toBe('POST');
    expect(importReq.request.body).toEqual({ slugs: ['alpha', 'beta'] });
    // localStorage must still exist before server responds
    expect(localStorage.getItem(ToolBookmarkService.storageKey)).not.toBeNull();

    importReq.flush({
      importedCount: 2,
      alreadyBookmarkedCount: 0,
      ignoredSlugs: [],
      bookmarks: [makeBookmark('alpha'), makeBookmark('beta')],
    });
    await Promise.resolve();
    await Promise.resolve();

    expect(localStorage.getItem(ToolBookmarkService.storageKey)).toBeNull();
    expect(service.migrationError()).toBe(false);
    expect(service.getBookmarkedSlugs()).toEqual(['alpha', 'beta']);
  });

  it('retains localStorage on migration failure and clears it on successful retry', async () => {
    localStorage.setItem(ToolBookmarkService.storageKey, JSON.stringify(['alpha']));
    const service = createService();

    mockAuth.signIn('user-1', 'user1@example.test');
    TestBed.flushEffects();

    const failedImport = httpMock.expectOne('/api/bookmarks/import');
    failedImport.flush('Server error', { status: 500, statusText: 'Internal Server Error' });
    await Promise.resolve();
    await Promise.resolve();

    // Fallback GET /api/bookmarks runs after import failure
    const fallbackGet = httpMock.expectOne('/api/bookmarks');
    fallbackGet.flush([]);
    await Promise.resolve();
    await Promise.resolve();

    expect(service.migrationError()).toBe(true);
    expect(localStorage.getItem(ToolBookmarkService.storageKey)).toBe(JSON.stringify(['alpha']));

    const retryPromise = service.retryMigration();
    const retryImport = httpMock.expectOne('/api/bookmarks/import');
    retryImport.flush({
      importedCount: 1,
      alreadyBookmarkedCount: 0,
      ignoredSlugs: [],
      bookmarks: [makeBookmark('alpha')],
    });
    const retryResult = await retryPromise;

    expect(retryResult).toBe(true);
    expect(service.migrationError()).toBe(false);
    expect(localStorage.getItem(ToolBookmarkService.storageKey)).toBeNull();
    expect(service.getBookmarkedSlugs()).toEqual(['alpha']);
  });

  it('prevents bookmark leakage when switching accounts', async () => {
    const service = createService();

    mockAuth.signIn('user-1', 'user1@example.test');
    TestBed.flushEffects();
    httpMock.expectOne('/api/bookmarks').flush([makeBookmark('user1-tool')]);
    await Promise.resolve();
    await Promise.resolve();
    expect(service.getBookmarkedSlugs()).toEqual(['user1-tool']);

    mockAuth.signOut();
    TestBed.flushEffects();
    expect(service.getBookmarkedSlugs()).toEqual([]);

    mockAuth.signIn('user-2', 'user2@example.test');
    TestBed.flushEffects();
    httpMock.expectOne('/api/bookmarks').flush([makeBookmark('user2-tool')]);
    await Promise.resolve();
    await Promise.resolve();
    expect(service.getBookmarkedSlugs()).toEqual(['user2-tool']);
  });

  it('adds and removes server bookmarks when authenticated', async () => {
    const service = createService();
    mockAuth.signIn('user-1', 'user1@example.test');
    TestBed.flushEffects();
    httpMock.expectOne('/api/bookmarks').flush([]);
    await Promise.resolve();
    await Promise.resolve();

    expect(service.add('new-tool')).toBe('added');
    const postReq = httpMock.expectOne('/api/bookmarks/new-tool');
    expect(postReq.request.method).toBe('POST');
    postReq.flush(makeBookmark('new-tool', 'New Tool'));
    await Promise.resolve();
    expect(service.isBookmarked('new-tool')).toBe(true);

    service.remove('new-tool');
    const delReq = httpMock.expectOne('/api/bookmarks/new-tool');
    expect(delReq.request.method).toBe('DELETE');
    delReq.flush(null, { status: 204, statusText: 'No Content' });
    await Promise.resolve();
    expect(service.isBookmarked('new-tool')).toBe(false);
  });
});
