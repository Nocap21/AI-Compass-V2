import { ComponentFixture, TestBed } from '@angular/core/testing';
import { BrandLogoComponent } from './brand-logo';

describe('BrandLogoComponent', () => {
  let fixture: ComponentFixture<BrandLogoComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [BrandLogoComponent],
    }).compileComponents();

    fixture = TestBed.createComponent(BrandLogoComponent);
    fixture.detectChanges();
  });

  it('renders the AI Compass wordmark and compass SVG by default', () => {
    const el: HTMLElement = fixture.nativeElement;
    expect(el.classList.contains('size-md')).toBe(true);
    expect(el.classList.contains('theme-auto')).toBe(true);
    expect(el.querySelector('svg.brand-emblem')).not.toBeNull();
    expect(el.querySelector('.brand-wordmark')?.textContent?.trim()).toBe('AI Compass');
    expect(el.textContent).not.toContain('V2');
    expect(el.textContent).not.toContain('✦');
  });

  it('supports hiding the wordmark and changing size/theme', () => {
    fixture.componentRef.setInput('showWordmark', false);
    fixture.componentRef.setInput('size', 'lg');
    fixture.componentRef.setInput('theme', 'dark');
    fixture.detectChanges();

    const el: HTMLElement = fixture.nativeElement;
    expect(el.classList.contains('size-lg')).toBe(true);
    expect(el.classList.contains('theme-dark')).toBe(true);
    expect(el.querySelector('.brand-wordmark')).toBeNull();
  });

  it('sets accessible title when non-decorative and aria-hidden when decorative', () => {
    const el: HTMLElement = fixture.nativeElement;
    const svg = el.querySelector('svg.brand-emblem')!;
    expect(svg.getAttribute('role')).toBe('img');
    expect(svg.querySelector('title')?.textContent?.trim()).toBe('AI Compass');

    fixture.componentRef.setInput('decorative', true);
    fixture.detectChanges();

    expect(svg.getAttribute('aria-hidden')).toBe('true');
    expect(svg.getAttribute('role')).toBeNull();
    expect(svg.querySelector('title')).toBeNull();
  });
});
