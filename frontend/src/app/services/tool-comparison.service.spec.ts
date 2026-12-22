import { ToolComparisonService } from './tool-comparison.service';

describe('ToolComparisonService', () => {
  beforeEach(() => localStorage.removeItem(ToolComparisonService.storageKey));
  afterEach(() => localStorage.removeItem(ToolComparisonService.storageKey));

  it('adds unique slugs, persists only slugs, and enforces the two-tool limit', () => {
    const service = new ToolComparisonService();

    expect(service.add('word-helper')).toBe('added');
    expect(service.add('word-helper')).toBe('duplicate');
    expect(service.add('code-helper')).toBe('added');
    expect(service.add('third-tool')).toBe('limit');
    expect(service.getSelectedSlugs()).toEqual(['word-helper', 'code-helper']);
    expect(localStorage.getItem(ToolComparisonService.storageKey)).toBe(
      JSON.stringify(['word-helper', 'code-helper']),
    );
  });

  it('removes a selected slug and clears all selections', () => {
    const service = new ToolComparisonService();
    service.add('word-helper');
    service.add('code-helper');

    service.remove('word-helper');
    expect(service.isSelected('word-helper')).toBe(false);
    expect(service.getSelectedSlugs()).toEqual(['code-helper']);

    service.clear();
    expect(service.getSelectedSlugs()).toEqual([]);
    expect(localStorage.getItem(ToolComparisonService.storageKey)).toBe('[]');
  });

  it('restores valid selected slugs after service recreation', () => {
    const first = new ToolComparisonService();
    first.add('word-helper');
    first.add('code-helper');

    const restored = new ToolComparisonService();
    expect(restored.getSelectedSlugs()).toEqual(['word-helper', 'code-helper']);
  });

  it('ignores malformed and invalid localStorage entries safely', () => {
    localStorage.setItem(ToolComparisonService.storageKey, '{invalid json');
    expect(new ToolComparisonService().getSelectedSlugs()).toEqual([]);

    localStorage.setItem(ToolComparisonService.storageKey, JSON.stringify([
      'word-helper', 7, '', 'word-helper', 'code-helper', 'third-tool',
    ]));
    expect(new ToolComparisonService().getSelectedSlugs()).toEqual(['word-helper', 'code-helper']);
  });

  it('keeps selections usable when storage reads or writes throw', () => {
    const getItem = vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new Error('Storage unavailable');
    });
    const setItem = vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('Storage unavailable');
    });

    try {
      const service = new ToolComparisonService();
      expect(service.add('word-helper')).toBe('added');
      expect(service.getSelectedSlugs()).toEqual(['word-helper']);
    } finally {
      getItem.mockRestore();
      setItem.mockRestore();
    }
  });
});
