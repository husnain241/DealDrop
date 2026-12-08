import { Component } from '@angular/core';

@Component({
  selector: 'app-catalog-skeleton',
  template: `
    <p role="status">Loading deals&hellip;</p>
    <div class="cards" aria-hidden="true">
      @for (card of cards; track card) {
        <div class="card">
          <div class="image"></div>
          <div class="line"></div>
          <div class="line short"></div>
        </div>
      }
    </div>
  `,
  styles: `
    p {
      margin-block: 0 0.75rem;
      color: var(--dd-secondary);
    }
    .cards {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(min(100%, 17rem), 1fr));
      gap: 1.15rem;
    }
    .card {
      overflow: hidden;
      padding-block-end: 1rem;
      border: 1px solid var(--dd-border);
      border-radius: var(--dd-radius-lg);
      background: var(--dd-surface);
    }
    .image {
      aspect-ratio: 4 / 3;
      background: var(--dd-elevated);
    }
    .line {
      height: 0.75rem;
      margin: 1rem 1.25rem 0;
      border-radius: 1rem;
      background: var(--dd-hover);
    }
    .short {
      width: 40%;
    }
  `,
})
export class CatalogSkeleton {
  protected readonly cards = [1, 2, 3];
}
