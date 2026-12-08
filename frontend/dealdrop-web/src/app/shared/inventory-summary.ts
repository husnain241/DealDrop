import { Component, input } from '@angular/core';

interface Stock {
  totalStock: number;
  availableStock: number;
  heldStock: number;
  soldStock: number;
}

@Component({
  selector: 'app-inventory-summary',
  template: `
    <dl>
      <div>
        <dt>Total stock</dt>
        <dd>{{ stock().totalStock }}</dd>
      </div>
      <div>
        <dt>Available stock</dt>
        <dd>{{ stock().availableStock }}</dd>
      </div>
      <div>
        <dt>Held stock</dt>
        <dd>{{ stock().heldStock }}</dd>
      </div>
      <div>
        <dt>Sold stock</dt>
        <dd>{{ stock().soldStock }}</dd>
      </div>
    </dl>
    @if (stock().totalStock > 0) {
      <div
        class="distribution"
        role="img"
        [attr.aria-label]="
          'Stock distribution: ' +
          stock().availableStock +
          ' available, ' +
          stock().heldStock +
          ' held, ' +
          stock().soldStock +
          ' sold'
        "
      >
        <span class="available" [style.flex-grow]="stock().availableStock"></span>
        <span class="held" [style.flex-grow]="stock().heldStock"></span>
        <span class="sold" [style.flex-grow]="stock().soldStock"></span>
      </div>
    }
  `,
  styles: `
    :host {
      display: grid;
      gap: 0.75rem;
    }
    dl {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(min(100%, 8rem), 1fr));
      gap: 0.65rem;
      margin: 0;
    }
    dl div {
      padding: 0.85rem;
      border: 1px solid var(--dd-border);
      border-radius: var(--dd-radius);
      background: var(--dd-elevated);
    }
    dt {
      color: var(--dd-secondary);
      font-size: 0.85rem;
    }
    dd {
      margin: 0;
      font-size: 1.55rem;
      font-weight: 750;
      font-variant-numeric: tabular-nums;
    }
    .distribution {
      display: flex;
      overflow: hidden;
      height: 0.5rem;
      border-radius: 1rem;
    }
    .distribution span {
      flex-basis: 0;
    }
    .available {
      background: var(--dd-brand);
    }
    .held {
      background: var(--dd-gold);
    }
    .sold {
      background: var(--dd-info);
    }
  `,
})
export class InventorySummary {
  readonly stock = input.required<Stock>();
}
