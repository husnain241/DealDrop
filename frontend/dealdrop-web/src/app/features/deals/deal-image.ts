import { Component, computed, input, signal } from '@angular/core';
import { safeImageUrl } from './deal-rules';

@Component({
  selector: 'app-deal-image',
  template: `
    @if (url(); as source) {
      <img
        [src]="source"
        [alt]="title()"
        [attr.loading]="priority() ? null : 'lazy'"
        [attr.fetchpriority]="priority() ? 'high' : null"
        referrerpolicy="no-referrer"
        (error)="failed.set(source)"
      />
    } @else {
      <div class="image-fallback">
        <span aria-hidden="true">&#9671;</span>
        Image unavailable
      </div>
    }
  `,
  styles: `
    :host {
      display: flex;
      align-items: center;
      justify-content: center;
      width: 100%;
      aspect-ratio: var(--dd-image-aspect, 4 / 3);
      padding: var(--dd-image-padding, 0.85rem);
      overflow: hidden;
      background: var(--dd-image-bg, var(--dd-image-surface, #16171c));
    }
    img {
      display: block;
      width: 100%;
      height: 100%;
      min-width: 0;
      min-height: 0;
      object-fit: contain;
      object-position: center;
    }
    .image-fallback {
      display: grid;
      place-content: center;
      justify-items: center;
      gap: 0.35rem;
      width: 100%;
      height: 100%;
      color: var(--mat-sys-on-surface-variant);
      font-size: 0.875rem;
      text-align: center;
    }
    .image-fallback span {
      font-size: 2.25rem;
      color: var(--dd-muted);
    }
  `,
})
export class DealImage {
  readonly source = input.required<string>();
  readonly priority = input(false);
  readonly title = input('');
  protected readonly failed = signal<string | null>(null);
  protected readonly url = computed(() => {
    const url = safeImageUrl(this.source() ?? '');
    return url === this.failed() ? null : url;
  });
}
