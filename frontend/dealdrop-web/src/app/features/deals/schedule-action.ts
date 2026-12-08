import { DatePipe } from '@angular/common';
import { Component, DestroyRef, inject, input, output, signal, TemplateRef } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { finalize } from 'rxjs';
import { DealApi, StaffDeal, dealError } from './deal-api';

@Component({
  selector: 'app-schedule-deal',
  imports: [DatePipe, MatButtonModule, MatDialogModule],
  template: `
    <button mat-stroked-button type="button" (click)="open(confirmation)">Schedule</button>
    <ng-template #confirmation>
      <h2 mat-dialog-title>Schedule deal</h2>
      <mat-dialog-content>
        <p>
          Publish this deal with a start of {{ item().deal.goLiveAt | date: 'medium' }} and an end
          of {{ item().deal.endAt | date: 'medium' }}? Deal details will be locked after scheduling.
        </p>
        @if (error()) {
          <p class="error" role="alert">{{ error() }}</p>
        }
      </mat-dialog-content>
      <mat-dialog-actions align="end">
        <button mat-button mat-dialog-close type="button" [disabled]="pending()">Cancel</button>
        <button mat-flat-button type="button" (click)="schedule()" [disabled]="pending()">
          {{ pending() ? 'Scheduling...' : 'Confirm schedule' }}
        </button>
      </mat-dialog-actions>
    </ng-template>
  `,
  styles: '.error { color: var(--dd-error); }',
})
export class ScheduleAction {
  readonly item = input.required<StaffDeal>();
  readonly scheduled = output<StaffDeal>();
  private readonly api = inject(DealApi);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly pending = signal(false);
  private readonly dialog = inject(MatDialog);
  private confirmation?: MatDialogRef<unknown>;
  protected readonly error = signal('');

  constructor() {
    this.destroyRef.onDestroy(() => this.confirmation?.close());
  }

  protected open(template: TemplateRef<unknown>): void {
    if (this.confirmation) return;
    this.error.set('');
    const dialog = this.dialog.open(template, { width: '34rem' });
    this.confirmation = dialog;
    dialog
      .afterClosed()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        this.confirmation = undefined;
      });
  }

  protected schedule(): void {
    const dialog = this.confirmation;
    if (this.pending() || !dialog || this.item().deal.status !== 'Draft') return;
    dialog.disableClose = true;
    this.pending.set(true);
    this.error.set('');
    this.api
      .schedule(this.item().deal.id)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => {
          this.pending.set(false);
          dialog.disableClose = false;
        }),
      )
      .subscribe({
        next: (result) => {
          dialog.close();
          this.scheduled.emit(result);
        },
        error: (error: unknown) => this.error.set(dealError(error)),
      });
  }
}
