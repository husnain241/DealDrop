import { Component, computed, input, signal } from '@angular/core';
import { safeImageUrl } from './deal-rules';

@Component({
  selector: 'app-deal-image',
  template: `
    @if (url(); as source) {
      <img
        [src]="source"
        [alt]="title()"
        loading="lazy"
        referrerpolicy="no-referrer"
        (error)="failed.set(source)"
      />
    } @else {
      <div class="image-fallback">Image unavailable</div>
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
      place-items: center;
      color: var(--mat-sys-on-surface-variant);
    }
  `,
})
export class DealImage {
  readonly source = input.required<string>();
  readonly title = input('');
  protected readonly failed = signal<string | null>(null);
  protected readonly url = computed(() => {
    const url = safeImageUrl(this.source());
    return url === this.failed() ? null : url;
  });
}
