/**
 * Resets the viewport scroll position to the absolute top immediately.
 */
export function scrollDocumentToTop(document: Document): void {
  const win = document.defaultView;
  if (win && typeof win.scrollTo === 'function') {
    try {
      win.scrollTo({ top: 0, left: 0, behavior: 'instant' });
    } catch {
      win.scrollTo(0, 0);
    }
  }
  if (document.documentElement) {
    document.documentElement.scrollTop = 0;
  }
  if (document.body) {
    document.body.scrollTop = 0;
  }
}

/**
 * Returns true when a click event uses a non-primary button or modifier key so native link behavior is preserved.
 */
export function isModifiedNavigationClick(event: Event): boolean {
  if (typeof MouseEvent !== 'undefined' && event instanceof MouseEvent) {
    return event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey;
  }
  return false;
}
