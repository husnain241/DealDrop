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
      display: grid;
      aspect-ratio: 4 / 3;
      overflow: hidden;
      background: var(--mat-sys-surface-container);
    }
    img {
      width: 100%;
      height: 100%;
      min-height: 0;
      object-fit: cover;
    }
    .image-fallback {
      display: grid;
      place-content: center;
      justify-items: center;
      gap: 0.35rem;
      color: var(--mat-sys-on-surface-variant);
    }
    .image-fallback span {
      font-size: 2.5rem;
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
    const url = safeImageUrl(this.source());
    return url === this.failed() ? null : url;
  });
}
