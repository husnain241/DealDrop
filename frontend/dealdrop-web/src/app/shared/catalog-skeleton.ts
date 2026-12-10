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
      grid-template-columns: repeat(3, minmax(0, 1fr));
      gap: 1.5rem;
    }
    @media (max-width: 64rem) {
      .cards {
        grid-template-columns: repeat(2, minmax(0, 1fr));
        gap: 1.25rem;
      }
    }
    @media (max-width: 40rem) {
      .cards {
        grid-template-columns: minmax(0, 1fr);
        gap: 1rem;
      }
    }
    .card {
      overflow: hidden;
      padding-block-end: 1.25rem;
      border: 1px solid var(--dd-border);
      border-radius: var(--dd-radius-lg);
      background: var(--dd-surface);
    }
    .image {
      aspect-ratio: 4 / 3;
      background: var(--dd-image-surface, #16171c);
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
  protected readonly cards = [1, 2, 3, 4, 5, 6];
}
