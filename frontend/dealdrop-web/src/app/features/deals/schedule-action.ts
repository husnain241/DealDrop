import { DatePipe } from '@angular/common';
import { Component, DestroyRef, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { finalize } from 'rxjs';
import { DealApi, StaffDeal, dealError } from './deal-api';

@Component({
  selector: 'app-schedule-deal',
  imports: [DatePipe, MatButtonModule],
  template: `
    @if (confirming()) {
      <div class="confirmation">
        <p>
          Publish this deal with a start of {{ item().deal.goLiveAt | date: 'medium' }} and an end
          of {{ item().deal.endAt | date: 'medium' }}? Deal details will be locked after scheduling.
        </p>
        <div class="buttons">
          <button mat-flat-button type="button" (click)="schedule()" [disabled]="pending()">
            {{ pending() ? 'Scheduling…' : 'Confirm schedule' }}
          </button>
          <button mat-button type="button" (click)="confirming.set(false)" [disabled]="pending()">
            Cancel
          </button>
        </div>
      </div>
    } @else {
      <button mat-stroked-button type="button" (click)="open()">Schedule</button>
    }
    @if (error()) {
      <p class="error" role="alert">{{ error() }}</p>
    }
  `,
  styles: `
    :host {
      display: grid;
      gap: 0.5rem;
    }
    .confirmation {
      padding: 0.85rem;
      border-radius: 0.75rem;
      background: var(--mat-sys-surface-container);
    }
    p {
      margin: 0;
    }
    .buttons {
      display: flex;
      flex-wrap: wrap;
      gap: 0.5rem;
      margin-top: 0.65rem;
    }
    .error {
      color: var(--mat-sys-error);
    }
  `,
})
export class ScheduleAction {
  readonly item = input.required<StaffDeal>();
  readonly scheduled = output<StaffDeal>();
  private readonly api = inject(DealApi);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly pending = signal(false);
  protected readonly confirming = signal(false);
  protected readonly error = signal('');

  protected open(): void {
    this.error.set('');
    this.confirming.set(true);
  }

  protected schedule(): void {
    if (this.pending() || !this.confirming() || this.item().deal.status !== 'Draft') return;
    this.pending.set(true);
    this.error.set('');
    this.api
      .schedule(this.item().deal.id)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.pending.set(false)),
      )
      .subscribe({
        next: (result) => {
          this.confirming.set(false);
          this.scheduled.emit(result);
        },
        error: (error: unknown) => this.error.set(dealError(error)),
      });
  }
}
