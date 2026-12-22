import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { computed, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AuthService } from '../auth/auth.service';
import type { AuthenticatedUser } from '../auth/auth.models';
import { CollectionService } from './collection.service';

class MockAuthService {
  private readonly token = signal<string | null>(null);
  readonly currentUser = signal<AuthenticatedUser | null>(null);
  readonly isAuthenticated = computed(() => this.token() !== null && this.currentUser() !== null);

  signIn(userId: string): void {
    this.token.set(`token-${userId}`);
    this.currentUser.set({ id: userId, email: `${userId}@example.test`, roles: ['User'], fullName: 'User' });
  }

  signOut(): void {
    this.token.set(null);
    this.currentUser.set(null);
  }
}

describe('CollectionService', () => {
  let mockAuth: MockAuthService;
  let httpMock: HttpTestingController;
  let service: CollectionService;

  beforeEach(() => {
    mockAuth = new MockAuthService();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: mockAuth },
      ],
    });
    httpMock = TestBed.inject(HttpTestingController);
    service = TestBed.inject(CollectionService);
  });

  afterEach(() => {
    httpMock.verify();
    TestBed.resetTestingModule();
  });

  it('loads, creates, updates, deletes collections and manages tool membership', async () => {
    mockAuth.signIn('user-1');
    TestBed.flushEffects();

    httpMock.expectOne('/api/collections').flush([]);
    await Promise.resolve();

    const createPromise = service.createCollection({ name: 'Writing', description: 'Notes' });
    const createReq = httpMock.expectOne('/api/collections');
    expect(createReq.request.method).toBe('POST');
    createReq.flush({
      id: 10,
      name: 'Writing',
      description: 'Notes',
      itemCount: 0,
      createdAt: '2026-12-22T00:00:00Z',
      updatedAt: '2026-12-22T00:00:00Z',
      items: [],
    });
    await createPromise;
    expect(service.collections().length).toBe(1);

    const addPromise = service.addTool(10, 'writer-pro');
    const addReq = httpMock.expectOne('/api/collections/10/tools/writer-pro');
    expect(addReq.request.method).toBe('POST');
    addReq.flush({
      id: 5,
      name: 'Writer Pro',
      slug: 'writer-pro',
      shortDescription: 'Writing tool',
      officialUrl: 'https://example.test/writer-pro',
      logoUrl: null,
      category: null,
      createdAt: '2026-12-01T00:00:00Z',
      addedAt: '2026-12-22T01:00:00Z',
    });
    await addPromise;
    expect(service.containsTool(10, 'writer-pro')).toBe(true);
    expect(service.collections()[0].itemCount).toBe(1);

    const updatePromise = service.updateCollection(10, { name: 'Writing Renamed', description: null });
    const updateReq = httpMock.expectOne('/api/collections/10');
    expect(updateReq.request.method).toBe('PUT');
    updateReq.flush({
      id: 10,
      name: 'Writing Renamed',
      description: null,
      itemCount: 1,
      createdAt: '2026-12-22T00:00:00Z',
      updatedAt: '2026-12-22T02:00:00Z',
      items: [
        {
          id: 5,
          name: 'Writer Pro',
          slug: 'writer-pro',
          shortDescription: 'Writing tool',
          officialUrl: 'https://example.test/writer-pro',
          logoUrl: null,
          category: null,
          createdAt: '2026-12-01T00:00:00Z',
          addedAt: '2026-12-22T01:00:00Z',
        },
      ],
    });
    await updatePromise;
    expect(service.collections()[0].name).toBe('Writing Renamed');

    const removePromise = service.removeTool(10, 'writer-pro');
    const removeReq = httpMock.expectOne('/api/collections/10/tools/writer-pro');
    expect(removeReq.request.method).toBe('DELETE');
    removeReq.flush(null, { status: 204, statusText: 'No Content' });
    await removePromise;
    expect(service.containsTool(10, 'writer-pro')).toBe(false);

    const deletePromise = service.deleteCollection(10);
    const deleteReq = httpMock.expectOne('/api/collections/10');
    expect(deleteReq.request.method).toBe('DELETE');
    deleteReq.flush(null, { status: 204, statusText: 'No Content' });
    await deletePromise;
    expect(service.collections()).toEqual([]);
  });

  it('clears collections on sign out to prevent cross-user leakage', async () => {
    mockAuth.signIn('user-1');
    TestBed.flushEffects();
    httpMock.expectOne('/api/collections').flush([
      {
        id: 1,
        name: 'User 1 Stack',
        description: null,
        itemCount: 0,
        toolSlugs: [],
        createdAt: '2026-12-22T00:00:00Z',
        updatedAt: '2026-12-22T00:00:00Z',
      },
    ]);
    await Promise.resolve();
    expect(service.collections().length).toBe(1);

    mockAuth.signOut();
    TestBed.flushEffects();
    expect(service.collections()).toEqual([]);
  });
});
