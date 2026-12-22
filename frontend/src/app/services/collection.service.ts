import { HttpClient, HttpContext } from '@angular/common/http';
import { effect, inject, Injectable, signal } from '@angular/core';
import { firstValueFrom, Observable } from 'rxjs';
import { AUTHENTICATED_API_REQUEST } from '../auth/auth-http-context';
import { AuthService } from '../auth/auth.service';
import { API_BASE_URL } from '../config/api.config';
import type {
  CollectionDetail,
  CollectionSummary,
  CollectionToolItem,
  CollectionUpsertRequest,
} from '../models/collection';

@Injectable({ providedIn: 'root' })
export class CollectionService {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly collectionsUrl = `${API_BASE_URL.replace(/\/$/, '')}/collections`;
  private readonly authContext = new HttpContext().set(AUTHENTICATED_API_REQUEST, true);

  private activeUserId: string | null = null;
  private loadGeneration = 0;

  readonly collections = signal<CollectionSummary[]>([]);
  readonly loading = signal(false);
  readonly error = signal(false);

  constructor() {
    effect(() => {
      const candidateAuth = (this.auth as { isAuthenticated?: (() => boolean) | boolean }).isAuthenticated;
      const isAuthenticated = typeof candidateAuth === 'function' ? candidateAuth() : Boolean(candidateAuth);
      const candidateUser = (this.auth as { currentUser?: (() => { id?: string } | null) | { id?: string } | null }).currentUser;
      const user = typeof candidateUser === 'function' ? candidateUser() : candidateUser;
      const userId = user?.id ?? null;

      if (!isAuthenticated || !userId) {
        if (this.activeUserId !== null) {
          this.loadGeneration++;
          this.activeUserId = null;
          this.collections.set([]);
          this.loading.set(false);
          this.error.set(false);
        }
        return;
      }

      if (this.activeUserId !== userId) {
        this.activeUserId = userId;
        this.collections.set([]);
        this.error.set(false);
        void this.loadCollections();
      }
    });
  }

  async loadCollections(): Promise<void> {
    const userId = this.activeUserId;
    if (!this.auth.isAuthenticated() || !userId) return;

    const generation = ++this.loadGeneration;
    this.loading.set(true);
    this.error.set(false);
    try {
      const items = await firstValueFrom(
        this.http.get<CollectionSummary[]>(this.collectionsUrl, { context: this.authContext }),
      );
      if (this.loadGeneration !== generation || this.activeUserId !== userId) return;
      this.collections.set(items);
      this.error.set(false);
    } catch {
      if (this.loadGeneration !== generation || this.activeUserId !== userId) return;
      this.error.set(true);
    } finally {
      if (this.loadGeneration === generation && this.activeUserId === userId) {
        this.loading.set(false);
      }
    }
  }

  getCollection(id: number): Observable<CollectionDetail> {
    return this.http.get<CollectionDetail>(`${this.collectionsUrl}/${id}`, {
      context: this.authContext,
    });
  }

  async createCollection(request: CollectionUpsertRequest): Promise<CollectionDetail> {
    const userId = this.activeUserId;
    const created = await firstValueFrom(
      this.http.post<CollectionDetail>(this.collectionsUrl, request, {
        context: this.authContext,
      }),
    );
    if (this.activeUserId !== userId) return created;
    const summary: CollectionSummary = {
      id: created.id,
      name: created.name,
      description: created.description,
      itemCount: created.itemCount,
      toolSlugs: created.items.map((item) => item.slug),
      createdAt: created.createdAt,
      updatedAt: created.updatedAt,
    };
    this.collections.update((list) => [summary, ...list]);
    return created;
  }

  async updateCollection(id: number, request: CollectionUpsertRequest): Promise<CollectionDetail> {
    const userId = this.activeUserId;
    const updated = await firstValueFrom(
      this.http.put<CollectionDetail>(`${this.collectionsUrl}/${id}`, request, {
        context: this.authContext,
      }),
    );
    if (this.activeUserId !== userId) return updated;
    this.collections.update((list) =>
      list.map((item) =>
        item.id === id
          ? {
              ...item,
              name: updated.name,
              description: updated.description,
              itemCount: updated.itemCount,
              toolSlugs: updated.items.map((entry) => entry.slug),
              updatedAt: updated.updatedAt,
            }
          : item,
      ),
    );
    return updated;
  }

  async deleteCollection(id: number): Promise<void> {
    const userId = this.activeUserId;
    await firstValueFrom(
      this.http.delete<void>(`${this.collectionsUrl}/${id}`, {
        context: this.authContext,
      }),
    );
    if (this.activeUserId !== userId) return;
    this.collections.update((list) => list.filter((item) => item.id !== id));
  }

  async addTool(collectionId: number, toolSlug: string): Promise<CollectionToolItem> {
    const userId = this.activeUserId;
    const added = await firstValueFrom(
      this.http.post<CollectionToolItem>(
        `${this.collectionsUrl}/${collectionId}/tools/${encodeURIComponent(toolSlug)}`,
        {},
        { context: this.authContext },
      ),
    );
    if (this.activeUserId !== userId) return added;
    this.collections.update((list) =>
      list.map((item) => {
        if (item.id !== collectionId || item.toolSlugs.includes(added.slug)) return item;
        const toolSlugs = [...item.toolSlugs, added.slug];
        return { ...item, toolSlugs, itemCount: toolSlugs.length, updatedAt: added.addedAt };
      }),
    );
    return added;
  }

  async removeTool(collectionId: number, toolSlug: string): Promise<void> {
    const userId = this.activeUserId;
    await firstValueFrom(
      this.http.delete<void>(
        `${this.collectionsUrl}/${collectionId}/tools/${encodeURIComponent(toolSlug)}`,
        { context: this.authContext },
      ),
    );
    if (this.activeUserId !== userId) return;
    this.collections.update((list) =>
      list.map((item) => {
        if (item.id !== collectionId) return item;
        const toolSlugs = item.toolSlugs.filter((slug) => slug !== toolSlug);
        return { ...item, toolSlugs, itemCount: toolSlugs.length };
      }),
    );
  }

  containsTool(collectionId: number, toolSlug: string): boolean {
    return this.collections().some(
      (item) => item.id === collectionId && item.toolSlugs.includes(toolSlug),
    );
  }
}
