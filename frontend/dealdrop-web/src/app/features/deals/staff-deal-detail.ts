import { CurrencyPipe, DatePipe } from '@angular/common';
import { Component, DestroyRef, inject, signal, TemplateRef } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { BehaviorSubject, catchError, EMPTY, finalize, forkJoin, switchMap, tap } from 'rxjs';
import { InventorySummary } from '../../shared/inventory-summary';
import { RecordReference } from '../../shared/record-reference';
import { AuthService } from '../auth/auth.service';
import { DealApi, dealError, Inventory, StaffDeal } from './deal-api';
import { adjustmentError } from './deal-form-rules';
import { DealImage } from './deal-image';
import { staffActions } from './deal-rules';
import { DealStatus } from './deal-status';
import { ScheduleAction } from './schedule-action';

@Component({
  selector: 'app-staff-deal-detail',
  imports: [
    CurrencyPipe,
    DatePipe,
    ReactiveFormsModule,
    RouterLink,
    MatButtonModule,
    MatDialogModule,
    MatFormFieldModule,
    MatInputModule,
    MatProgressSpinnerModule,
    DealImage,
    DealStatus,
    ScheduleAction,
    InventorySummary,
    RecordReference,
  ],
  templateUrl: './staff-deal-detail.html',
  styleUrls: ['./deal-ui.scss'],
  styles: `
    .overview {
      display: grid;
      grid-template-columns: minmax(0, 1fr) minmax(0, 2fr);
      gap: 1rem;
      align-items: start;
    }
    .overview app-deal-image {
      border: 1px solid var(--dd-border);
      border-radius: var(--dd-radius);
    }
    .overview section,
    .inventory {
      display: grid;
      gap: 0.85rem;
    }
    .description {
      white-space: pre-wrap;
      overflow-wrap: anywhere;
    }
    .adjustment-fields {
      display: grid;
      gap: 0.65rem;
      padding-block-start: 0.5rem;
    }
    @media (max-width: 50rem) {
      .overview {
        grid-template-columns: 1fr;
      }
    }
  `,
})
export class StaffDealDetail {
  private readonly api = inject(DealApi);
  private readonly destroyRef = inject(DestroyRef);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly dialog = inject(MatDialog);
  private adjustmentDialog?: MatDialogRef<unknown>;
  protected readonly user = inject(AuthService).user;
  protected readonly actions = staffActions;
  protected readonly item = signal<StaffDeal | null>(null);
  protected readonly inventory = signal<Inventory | null>(null);
  protected readonly loading = signal(true);
  protected readonly pending = signal(false);
  protected readonly error = signal('');
  protected readonly adjustmentProblem = signal('');
  protected readonly notice = signal(
    (this.router.currentNavigation()?.extras.state?.['dealNotice'] as string | undefined) ?? '',
  );
  private readonly request = new BehaviorSubject(this.route.snapshot.paramMap.get('id')!);
  private readonly fb = inject(FormBuilder);
  protected readonly adjustment = this.fb.group({
    quantityDelta: this.fb.control<number | null>(null, Validators.required),
    reason: this.fb.nonNullable.control('', [Validators.required, Validators.maxLength(500)]),
  });

  constructor() {
    this.destroyRef.onDestroy(() => this.adjustmentDialog?.close());
    this.route.paramMap.pipe(takeUntilDestroyed()).subscribe((params) => {
      const id = params.get('id')!;
      if (id !== this.request.value) {
        this.adjustmentDialog?.close();
        this.adjustment.reset();
        this.notice.set('');
        this.request.next(id);
      }
    });
    this.request
      .pipe(
        tap(() => {
          this.loading.set(true);
          this.error.set('');
          this.adjustmentProblem.set('');
        }),
        switchMap((id) =>
          forkJoin({ item: this.api.staffDeal(id), inventory: this.api.inventory(id) }).pipe(
            catchError((error: unknown) => {
              this.item.set(null);
              this.inventory.set(null);
              this.error.set(dealError(error));
              this.loading.set(false);
              return EMPTY;
            }),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe(({ item, inventory }) => {
        this.item.set(item);
        this.inventory.set(inventory);
        this.loading.set(false);
      });
  }

  protected refresh(): void {
    this.request.next(this.request.value);
  }

  protected scheduled(): void {
    this.notice.set('Deal scheduled.');
    this.refresh();
  }

  protected openAdjustment(template: TemplateRef<unknown>): void {
    if (this.pending()) return;
    this.adjustment.reset();
    this.adjustmentProblem.set('');
    const dialog = this.dialog.open(template, { width: '34rem' });
    this.adjustmentDialog = dialog;
    dialog
      .afterClosed()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        if (this.adjustmentDialog === dialog) this.adjustmentDialog = undefined;
      });
  }

  protected adjust(): void {
    const item = this.item();
    const inventory = this.inventory();
    if (
      this.pending() ||
      this.loading() ||
      !item ||
      !inventory ||
      !staffActions(this.user(), item).adjust
    )
      return;
    this.adjustment.markAllAsTouched();
    const { quantityDelta, reason } = this.adjustment.getRawValue();
    const problem = adjustmentError(quantityDelta, reason, inventory);
    if (problem || quantityDelta === null) {
      this.adjustmentProblem.set(problem ?? 'Enter an adjustment quantity.');
      return;
    }
    this.pending.set(true);
    if (this.adjustmentDialog) this.adjustmentDialog.disableClose = true;
    this.adjustmentProblem.set('');
    this.notice.set('');
    this.api
      .adjust(item.deal.id, { quantityDelta, reason: reason.trim() })
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => {
          this.pending.set(false);
          if (this.adjustmentDialog) this.adjustmentDialog.disableClose = false;
        }),
      )
      .subscribe({
        next: () => {
          if (this.request.value !== item.deal.id) return;
          this.adjustmentDialog?.close();
          this.notice.set('Stock adjusted.');
          this.adjustment.reset();
          this.refresh();
        },
        error: (error: unknown) => {
          if (this.request.value === item.deal.id) this.adjustmentProblem.set(dealError(error));
        },
      });
  }
}
