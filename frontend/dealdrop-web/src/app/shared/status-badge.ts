import { Component, input } from '@angular/core';

export type StatusTone = 'success' | 'warning' | 'info' | 'danger' | 'neutral';

@Component({
  selector: 'app-status-badge',
  template: '<span [attr.data-tone]="tone()"><ng-content /></span>',
  styles: `
    span {
      display: inline-flex;
      align-items: center;
      gap: 0.4rem;
      padding: 0.18rem 0.65rem;
      border: 1px solid var(--dd-border);
      border-radius: 2rem;
      background: var(--dd-elevated);
      color: var(--dd-muted);
      font-size: 0.8rem;
      font-weight: 700;
      white-space: nowrap;
    }
    span::before {
      content: '';
      width: 0.4rem;
      aspect-ratio: 1;
      border-radius: 50%;
      background: currentColor;
    }
    [data-tone='success'] {
      color: #a7f3d0;
      background: #07382b;
    }
    [data-tone='warning'] {
      color: var(--dd-gold);
      background: #34280d;
    }
    [data-tone='info'] {
      color: var(--dd-info);
      background: #18283d;
    }
    [data-tone='danger'] {
      color: var(--dd-error);
      background: #381e25;
    }
  `,
})
export class StatusBadge {
  readonly tone = input<StatusTone>('neutral');
}
