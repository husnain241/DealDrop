import { Component, input } from '@angular/core';
import { DealStatus as Status } from './deal-api';
import { statusLabel } from './deal-rules';

@Component({
  selector: 'app-deal-status',
  template: '<span [class]="status().toLowerCase()">{{ label(status()) }}</span>',
  styles: `
    span {
      display: inline-block;
      padding: 0.25rem 0.65rem;
      border-radius: 1rem;
      background: var(--mat-sys-surface-container-high);
      font-size: 0.875rem;
      font-weight: 650;
      white-space: nowrap;
    }
    .live {
      background: #d9f4e6;
      color: #145338;
    }
    .scheduled {
      background: var(--mat-sys-secondary-container);
      color: var(--mat-sys-on-secondary-container);
    }
    .soldout {
      background: #ffedce;
      color: #66440b;
    }
  `,
})
export class DealStatus {
  readonly status = input.required<Status>();
  protected readonly label = statusLabel;
}
