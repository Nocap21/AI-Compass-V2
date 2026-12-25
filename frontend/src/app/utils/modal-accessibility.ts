const FOCUSABLE_SELECTOR = [
  'a[href]',
  'button:not([disabled])',
  'input:not([disabled])',
  'select:not([disabled])',
  'textarea:not([disabled])',
  '[tabindex]:not([tabindex="-1"])',
].join(', ');

export interface ModalFocusOptions {
  document: Document;
  getDialogElement: () => HTMLElement | null;
  canClose: () => boolean;
  onClose: () => void;
}

export class ModalFocusTrap {
  private active = false;
  private previousFocus: HTMLElement | null = null;
  private readonly document: Document;
  private readonly getDialogElement: () => HTMLElement | null;
  private readonly canClose: () => boolean;
  private readonly onClose: () => void;

  constructor(options: ModalFocusOptions) {
    this.document = options.document;
    this.getDialogElement = options.getDialogElement;
    this.canClose = options.canClose;
    this.onClose = options.onClose;
  }

  activate(): void {
    if (this.active) return;
    this.active = true;
    this.previousFocus = this.document.activeElement instanceof HTMLElement ? this.document.activeElement : null;
    this.document.addEventListener('keydown', this.handleKeyDown);
    this.document.addEventListener('focusin', this.handleFocusIn);
    queueMicrotask(() => {
      if (this.active) {
        this.focusInitialElement();
      }
    });
  }

  deactivate(): void {
    if (!this.active) return;
    this.active = false;
    this.document.removeEventListener('keydown', this.handleKeyDown);
    this.document.removeEventListener('focusin', this.handleFocusIn);
    const target = this.previousFocus;
    this.previousFocus = null;
    if (target && target.isConnected) {
      target.focus();
    }
  }

  private focusInitialElement(): void {
    const dialog = this.getDialogElement();
    if (!dialog) return;
    const focusables = this.getFocusableElements(dialog);
    if (focusables.length > 0) {
      focusables[0].focus();
      return;
    }
    dialog.focus();
  }

  private readonly handleKeyDown = (event: KeyboardEvent): void => {
    if (!this.active) return;
    const dialog = this.getDialogElement();
    if (!dialog) return;

    if (event.key === 'Escape') {
      if (this.canClose()) {
        event.preventDefault();
        this.onClose();
      }
      return;
    }

    if (event.key !== 'Tab') return;

    const focusables = this.getFocusableElements(dialog);
    if (focusables.length === 0) {
      event.preventDefault();
      dialog.focus();
      return;
    }

    const first = focusables[0];
    const last = focusables[focusables.length - 1];
    const activeElement = this.document.activeElement;

    if (event.shiftKey) {
      if (activeElement === first || !dialog.contains(activeElement) || activeElement === dialog) {
        event.preventDefault();
        last.focus();
      }
    } else if (activeElement === last || !dialog.contains(activeElement)) {
      event.preventDefault();
      first.focus();
    }
  };

  private readonly handleFocusIn = (event: FocusEvent): void => {
    if (!this.active) return;
    const dialog = this.getDialogElement();
    if (!dialog) return;
    const target = event.target;
    if (target instanceof Node && !dialog.contains(target)) {
      this.focusInitialElement();
    }
  };

  private getFocusableElements(dialog: HTMLElement): HTMLElement[] {
    return Array.from(dialog.querySelectorAll<HTMLElement>(FOCUSABLE_SELECTOR)).filter(
      (el) => el.getAttribute('aria-hidden') !== 'true' && el.tabIndex >= 0,
    );
  }
}
