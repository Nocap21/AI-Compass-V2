import { ToolComparisonService } from './tool-comparison.service';

describe('ToolComparisonService', () => {
  beforeEach(() => sessionStorage.removeItem(ToolComparisonService.storageKey));
  afterEach(() => sessionStorage.removeItem(ToolComparisonService.storageKey));

  it('adds unique slugs with names, persists to sessionStorage, and enforces the two-tool limit', () => {
    const service = new ToolComparisonService();

    expect(service.add('word-helper', 'Word Helper')).toBe('added');
    expect(service.add('word-helper', 'Word Helper')).toBe('duplicate');
    expect(service.count()).toBe(1);
    expect(service.canCompare()).toBe(false);

    expect(service.add('code-helper', 'Code Helper')).toBe('added');
    expect(service.add('third-tool', 'Third Tool')).toBe('limit');
    expect(service.count()).toBe(2);
    expect(service.canCompare()).toBe(true);
    expect(service.getSelectedSlugs()).toEqual(['word-helper', 'code-helper']);
    expect(service.selectedTools()).toEqual([
      { slug: 'word-helper', name: 'Word Helper' },
      { slug: 'code-helper', name: 'Code Helper' },
    ]);
    expect(sessionStorage.getItem(ToolComparisonService.storageKey)).toBe(
      JSON.stringify([
        { slug: 'word-helper', name: 'Word Helper' },
        { slug: 'code-helper', name: 'Code Helper' },
      ]),
    );
  });

  it('removes a selected slug, replaces a tool, and clears all selections', () => {
    const service = new ToolComparisonService();
    service.add('word-helper', 'Word Helper');
    service.add('code-helper', 'Code Helper');

    expect(service.replace('word-helper', 'code-helper', 'Code Helper')).toBe('duplicate');
    expect(service.replace('missing-slug', 'image-helper', 'Image Helper')).toBe('not-found');
    expect(service.replace('word-helper', 'image-helper', 'Image Helper')).toBe('replaced');
    expect(service.getSelectedSlugs()).toEqual(['image-helper', 'code-helper']);

    service.remove('image-helper');
    expect(service.isSelected('image-helper')).toBe(false);
    expect(service.getSelectedSlugs()).toEqual(['code-helper']);

    service.clear();
    expect(service.getSelectedSlugs()).toEqual([]);
    expect(sessionStorage.getItem(ToolComparisonService.storageKey)).toBe('[]');
  });

  it('restores valid selected tools after service recreation within the tab session', () => {
    const first = new ToolComparisonService();
    first.add('word-helper', 'Word Helper');
    first.add('code-helper', 'Code Helper');

    const restored = new ToolComparisonService();
    expect(restored.getSelectedSlugs()).toEqual(['word-helper', 'code-helper']);
    expect(restored.selectedTools()).toEqual([
      { slug: 'word-helper', name: 'Word Helper' },
      { slug: 'code-helper', name: 'Code Helper' },
    ]);
  });

  it('ignores malformed and invalid sessionStorage entries safely', () => {
    sessionStorage.setItem(ToolComparisonService.storageKey, '{invalid json');
    expect(new ToolComparisonService().getSelectedSlugs()).toEqual([]);

    sessionStorage.setItem(ToolComparisonService.storageKey, JSON.stringify([
      'word-helper', 7, '', 'word-helper', { slug: 'code-helper', name: 'Code Helper' }, 'third-tool',
    ]));
    const service = new ToolComparisonService();
    expect(service.getSelectedSlugs()).toEqual(['word-helper', 'code-helper']);
    expect(service.selectedTools()).toEqual([
      { slug: 'word-helper' },
      { slug: 'code-helper', name: 'Code Helper' },
    ]);
  });

  it('keeps selections usable when sessionStorage reads or writes throw', () => {
    const getItem = vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new Error('Storage unavailable');
    });
    const setItem = vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('Storage unavailable');
    });

    try {
      const service = new ToolComparisonService();
      expect(service.add('word-helper', 'Word Helper')).toBe('added');
      expect(service.getSelectedSlugs()).toEqual(['word-helper']);
    } finally {
      getItem.mockRestore();
      setItem.mockRestore();
    }
  });
});
