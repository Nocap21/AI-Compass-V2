import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { catchError, forkJoin, map, Observable, of, switchMap } from 'rxjs';
import { API_BASE_URL } from '../config/api.config';
import type { ToolDetail } from '../models/tool-detail';
import type { ToolListItem } from '../models/tool-list-item';
import type { ToolListQuery } from '../models/tool-list-query';
import type { ToolMatchRequest, ToolMatchResponse } from '../models/tool-match';
import type { PagedResponse } from '../models/paged-response';

interface FeaturedToolSlot {
  readonly searchQuery: string;
  readonly primary: readonly string[];
  readonly aliases: readonly string[];
  readonly contains: readonly string[];
}

const FEATURED_TOOL_SLOTS: readonly FeaturedToolSlot[] = [
  {
    searchQuery: 'ChatGPT',
    primary: ['chatgpt'],
    aliases: ['chat gpt', 'openai chatgpt'],
    contains: ['chatgpt'],
  },
  {
    searchQuery: 'Claude',
    primary: ['claude'],
    aliases: ['claude ai', 'anthropic claude'],
    contains: ['claude'],
  },
  {
    searchQuery: 'Gemini',
    primary: ['google gemini'],
    aliases: ['gemini', 'gemini ai'],
    contains: ['google gemini', 'gemini'],
  },
  {
    searchQuery: 'Perplexity',
    primary: ['perplexity', 'perplexity ai'],
    aliases: ['perplexity search'],
    contains: ['perplexity'],
  },
  {
    searchQuery: 'Copilot',
    primary: ['github copilot'],
    aliases: ['copilot'],
    contains: ['github copilot'],
  },
  {
    searchQuery: 'Midjourney',
    primary: ['midjourney'],
    aliases: ['mid journey'],
    contains: ['midjourney'],
  },
];

@Injectable({
  providedIn: 'root',
})
export class AiToolService {
  private readonly http = inject(HttpClient);

  getTools(query: ToolListQuery = {}): Observable<PagedResponse<ToolListItem>> {
    let params = new HttpParams()
      .set('page', query.page ?? 1)
      .set('pageSize', query.pageSize ?? 20)
      .set('sortBy', query.sortBy ?? 'name')
      .set('sortDirection', query.sortDirection ?? 'asc');

    const search = query.search?.trim();
    if (search) {
      params = params.set('search', search);
    }

    if (query.categoryId != null) {
      params = params.set('categoryId', query.categoryId);
    }

    return this.http.get<PagedResponse<ToolListItem>>(`${API_BASE_URL}/tools`, { params });
  }

  getFeaturedTools(): Observable<ToolListItem[]> {
    return this.getTools({
      page: 1,
      pageSize: 100,
      sortBy: 'name',
      sortDirection: 'asc',
    }).pipe(
      switchMap((response) => {
        const matched = this.matchFeaturedSlots(response.items);
        if (response.totalPages <= 1 || matched.unmatchedSlots.length === 0) {
          return of(matched.tools);
        }

        // If the catalog spans multiple pages, fetch targeted matches for any slot absent from page 1.
        const lookups = matched.unmatchedSlots.map((slot) =>
          this.getTools({
            page: 1,
            pageSize: 20,
            search: slot.searchQuery,
            sortBy: 'name',
            sortDirection: 'asc',
          }).pipe(catchError(() => of(null))),
        );

        return forkJoin(lookups).pipe(
          map((results) => {
            const combined = new Map<number, ToolListItem>();
            for (const item of response.items) {
              combined.set(item.id, item);
            }
            for (const page of results) {
              for (const item of page?.items ?? []) {
                combined.set(item.id, item);
              }
            }
            return this.matchFeaturedSlots(Array.from(combined.values())).tools;
          }),
        );
      }),
    );
  }

  getToolBySlug(slug: string): Observable<ToolDetail> {
    return this.http.get<ToolDetail>(`${API_BASE_URL}/tools/${encodeURIComponent(slug)}`);
  }

  matchTools(query: string): Observable<ToolMatchResponse> {
    const body: ToolMatchRequest = { query };
    return this.http.post<ToolMatchResponse>(`${API_BASE_URL}/tools/match`, body);
  }

  private matchFeaturedSlots(items: readonly ToolListItem[]): {
    tools: ToolListItem[];
    unmatchedSlots: FeaturedToolSlot[];
  } {
    const usedIds = new Set<number>();
    const tools: ToolListItem[] = [];
    const unmatchedSlots: FeaturedToolSlot[] = [];

    for (const slot of FEATURED_TOOL_SLOTS) {
      let bestItem: ToolListItem | null = null;
      let bestScore = 0;

      for (const item of items) {
        if (usedIds.has(item.id)) continue;
        const score = this.scoreFeaturedMatch(item, slot);
        if (score > bestScore) {
          bestScore = score;
          bestItem = item;
        }
      }

      if (bestItem) {
        usedIds.add(bestItem.id);
        tools.push(bestItem);
      } else {
        unmatchedSlots.push(slot);
      }
    }

    return { tools, unmatchedSlots };
  }

  private scoreFeaturedMatch(item: ToolListItem, slot: FeaturedToolSlot): number {
    const name = this.normalizeToolKey(item.name);
    const slug = this.normalizeToolKey(item.slug);

    if (slot.primary.includes(name) || slot.primary.includes(slug)) {
      return 4;
    }
    if (slot.aliases.includes(name) || slot.aliases.includes(slug)) {
      return 3;
    }
    if (slot.contains.some((term) => name.includes(term) || slug.includes(term))) {
      return 2;
    }
    return 0;
  }

  private normalizeToolKey(value: string): string {
    return value
      .toLowerCase()
      .replace(/[-_&]+/g, ' ')
      .replace(/\s+/g, ' ')
      .trim();
  }
}
