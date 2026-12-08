import { Component, input } from '@angular/core';
import { DealStatus as Status } from './deal-api';
import { StatusBadge, StatusTone } from '../../shared/status-badge';
import { statusLabel } from './deal-rules';

@Component({
  selector: 'app-deal-status',
  imports: [StatusBadge],
  template:
    '<app-status-badge [tone]="tones[status()] ?? \'neutral\'">{{ label(status()) }}</app-status-badge>',
})
export class DealStatus {
  readonly status = input.required<Status>();
  protected readonly tones: Partial<Record<Status, StatusTone>> = {
    Live: 'success',
    Scheduled: 'info',
    SoldOut: 'warning',
  };
  protected readonly label = statusLabel;
}
