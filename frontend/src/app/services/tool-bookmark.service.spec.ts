import { ToolBookmarkService } from './tool-bookmark.service';

describe('ToolBookmarkService', () => {
  beforeEach(() => localStorage.removeItem(ToolBookmarkService.storageKey));
  afterEach(() => localStorage.removeItem(ToolBookmarkService.storageKey));

  it('adds unique slugs and persists only the slug array', () => {
    const service = new ToolBookmarkService();
    expect(service.add('word-helper')).toBe('added');
    expect(service.add('word-helper')).toBe('duplicate');
    expect(service.add('  ')).toBe('invalid');
    expect(service.getBookmarkedSlugs()).toEqual(['word-helper']);
    expect(localStorage.getItem(ToolBookmarkService.storageKey)).toBe(JSON.stringify(['word-helper']));
    expect(service.count()).toBe(1);
  });

  it('toggles a bookmark on and off', () => {
    const service = new ToolBookmarkService();
    expect(service.toggle('word-helper')).toBe(true);
    expect(service.isBookmarked('word-helper')).toBe(true);
    expect(service.toggle('word-helper')).toBe(false);
    expect(service.isBookmarked('word-helper')).toBe(false);
  });

  it('supports an unlimited number of unique bookmarks', () => {
    const service = new ToolBookmarkService();
    for (let index = 0; index < 125; index += 1) {
      expect(service.add(`tool-${index}`)).toBe('added');
    }
    expect(service.count()).toBe(125);
  });

  it('removes one bookmark and clears all bookmarks', () => {
    const service = new ToolBookmarkService();
    service.add('word-helper');
    service.add('code-helper');
    service.remove('word-helper');
    expect(service.getBookmarkedSlugs()).toEqual(['code-helper']);

    service.clear();
    expect(service.getBookmarkedSlugs()).toEqual([]);
    expect(localStorage.getItem(ToolBookmarkService.storageKey)).toBe('[]');
  });

  it('restores bookmarks after service recreation', () => {
    const original = new ToolBookmarkService();
    original.add('word-helper');
    original.add('code-helper');

    expect(new ToolBookmarkService().getBookmarkedSlugs()).toEqual(['word-helper', 'code-helper']);
  });

  it('handles malformed data and removes duplicate or invalid stored entries', () => {
    localStorage.setItem(ToolBookmarkService.storageKey, '{invalid json');
    expect(new ToolBookmarkService().getBookmarkedSlugs()).toEqual([]);

    localStorage.setItem(ToolBookmarkService.storageKey, JSON.stringify([
      'word-helper', 'word-helper', null, 4, '', '  code-helper  ',
    ]));
    expect(new ToolBookmarkService().getBookmarkedSlugs()).toEqual(['word-helper', 'code-helper']);
  });

  it('remains usable when localStorage reads and writes fail', () => {
    const getItem = vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new Error('Storage unavailable');
    });
    expect(new ToolBookmarkService().getBookmarkedSlugs()).toEqual([]);
    getItem.mockRestore();

    const setItem = vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('Storage unavailable');
    });
    try {
      const service = new ToolBookmarkService();
      expect(service.add('word-helper')).toBe('added');
      expect(service.isBookmarked('word-helper')).toBe(true);
    } finally {
      setItem.mockRestore();
    }
  });
});
