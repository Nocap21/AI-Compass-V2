import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

export type BrandLogoSize = 'sm' | 'md' | 'lg';
export type BrandLogoTheme = 'auto' | 'light' | 'dark';

let nextLogoId = 0;

/**
 * Reusable AI Compass brand emblem and optional wordmark.
 */
@Component({
  selector: 'app-brand-logo',
  templateUrl: './brand-logo.html',
  styleUrl: './brand-logo.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '[class]': 'hostClasses()',
  },
})
export class BrandLogoComponent {
  readonly size = input<BrandLogoSize>('md');
  readonly showWordmark = input(true);
  readonly theme = input<BrandLogoTheme>('auto');
  readonly decorative = input(false);
  readonly label = input('AI Compass');

  readonly titleId = `ai-compass-logo-title-${++nextLogoId}`;

  readonly hostClasses = computed(
    () => `brand-logo size-${this.size()} theme-${this.theme()}`,
  );
}
