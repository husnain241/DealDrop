import { DatePipe, DecimalPipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, LOCALE_ID, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { DateAdapter, provideNativeDateAdapter } from '@angular/material/core';
import { MatDatepickerModule } from '@angular/material/datepicker';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ActivatedRoute, RouterLink } from '@angular/router';
import {
  BehaviorSubject,
  catchError,
  combineLatest,
  distinctUntilChanged,
  EMPTY,
  map,
  switchMap,
} from 'rxjs';
import { InventorySummary } from '../../shared/inventory-summary';
import { DealApi, dealError, DealStatus, Page, StaffDeal } from '../deals/deal-api';
import { DealDateAdapter } from '../deals/deal-date-time';
import { statusLabel } from '../deals/deal-rules';
import { DealStatus as DealStatusBadge } from '../deals/deal-status';
import { calendarDate, moneyLabel, utcCalendarRange } from './analytics-display';
import { AnalyticsFilters, AnalyticsReport, TrendGranularity } from './analytics-models';
import { AnalyticsTrendChart } from './analytics-trend-chart';

@Component({
  selector: 'app-staff-analytics',
  imports: [
    DatePipe,
    DecimalPipe,
    RouterLink,
    ReactiveFormsModule,
    MatButtonModule,
    MatDatepickerModule,
    MatProgressSpinnerModule,
    DealStatusBadge,
    InventorySummary,
    AnalyticsTrendChart,
  ],
  providers: [provideNativeDateAdapter(), { provide: DateAdapter, useClass: DealDateAdapter }],
  templateUrl: './staff-analytics.html',
  styleUrls: ['../deals/deal-ui.scss', './staff-analytics.scss'],
})
export class StaffAnalytics {
  private readonly api = inject(DealApi);
  private readonly route = inject(ActivatedRoute);
  private readonly locale = inject(LOCALE_ID);
  private readonly fb = inject(FormBuilder);
  private readonly filters = new BehaviorSubject<AnalyticsFilters>({});
  private readonly dealPage = new BehaviorSubject(1);
  protected readonly dealId = signal(this.route.snapshot.paramMap.get('id'));
  protected readonly result = signal<AnalyticsReport | null>(null);
  protected readonly lastIncludedDay = computed(() => {
    const period = this.result()?.period;
    return period ? Date.parse(period.to) - 1 : null;
  });
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly filterError = signal('');
  protected readonly dealListError = signal('');
  protected readonly deals = signal<Page<StaffDeal> | null>(null);
  protected readonly selectedDeal = signal<StaffDeal | null>(null);
  protected readonly currencies = signal<string[]>([]);
  protected readonly dealStatuses: DealStatus[] = [
    'Draft',
    'Scheduled',
    'Live',
    'SoldOut',
    'Ended',
  ];
  protected readonly dealStatusLabel = statusLabel;
  protected readonly reservationStatuses = [
    { status: 'Held', label: 'Held' },
    { status: 'PaymentPending', label: 'Payment pending' },
    { status: 'Confirmed', label: 'Confirmed' },
    { status: 'Cancelled', label: 'Cancelled' },
    { status: 'Expired', label: 'Expired' },
  ];
  protected readonly form = this.fb.group({
    from: this.fb.control<Date | null>(null),
    through: this.fb.control<Date | null>(null),
    granularity: this.fb.nonNullable.control<TrendGranularity>('day'),
    dealId: this.fb.nonNullable.control(''),
    status: this.fb.nonNullable.control<DealStatus | ''>(''),
    trendCurrency: this.fb.nonNullable.control(''),
  });
  protected readonly selectedDealOutsidePage = computed(() => {
    const selected = this.selectedDeal();
    return selected && !this.deals()?.items.some((item) => item.deal.id === selected.deal.id)
      ? selected
      : null;
  });

  constructor() {
    const routeId = this.route.paramMap.pipe(
      map((params) => params.get('id')),
      distinctUntilChanged(),
    );
    combineLatest([routeId, this.filters])
      .pipe(
        switchMap(([id, filters]) => {
          this.dealId.set(id);
          this.loading.set(true);
          this.result.set(null);
          this.error.set('');
          return this.api.analytics(id, filters).pipe(
            catchError((error: unknown) => {
              this.error.set(analyticsError(error));
              this.loading.set(false);
              return EMPTY;
            }),
          );
        }),
        takeUntilDestroyed(),
      )
      .subscribe((report) => {
        this.result.set(report);
        this.loading.set(false);
        const currency = this.form.controls.trendCurrency.value;
        this.currencies.set([
          ...new Set([
            ...report.revenueByCurrency.map((sale) => sale.currency),
            ...(currency ? [currency] : []),
          ]),
        ]);
        if (!this.form.controls.from.value && !this.form.controls.through.value) {
          this.form.patchValue({
            from: calendarDate(report.period.from),
            through: calendarDate(report.period.to, true),
          });
        }
      });

    if (!this.dealId()) {
      this.dealPage
        .pipe(
          switchMap((page) => {
            this.dealListError.set('');
            return this.api.listStaff(page, 50).pipe(
              catchError((error: unknown) => {
                this.dealListError.set(dealError(error));
                return EMPTY;
              }),
            );
          }),
          takeUntilDestroyed(),
        )
        .subscribe((page) => this.deals.set(page));
    }
  }

  protected changeDealPage(page: number): void {
    this.dealPage.next(page);
  }

  protected rememberDeal(): void {
    const id = this.form.controls.dealId.value;
    this.selectedDeal.set(
      this.deals()?.items.find((item) => item.deal.id === id) ??
        (this.selectedDeal()?.deal.id === id ? this.selectedDeal() : null),
    );
  }

  protected apply(): void {
    // Each range input validates against the other input's current calendar value.
    this.form.controls.from.updateValueAndValidity();
    this.form.controls.through.updateValueAndValidity();
    const { from, through, granularity, dealId, status, trendCurrency } = this.form.getRawValue();
    const dates = from && through ? utcCalendarRange(from, through) : null;
    if (this.form.invalid || ((from || through) && !dates)) {
      this.filterError.set('Choose both dates in order, covering at most 366 UTC calendar days.');
      return;
    }

    this.filterError.set('');
    this.filters.next({
      ...dates,
      granularity,
      ...(!this.dealId() ? { dealId: dealId || undefined, status: status || undefined } : {}),
      trendCurrency: trendCurrency || undefined,
    });
  }

  protected refresh(): void {
    this.filters.next(this.filters.value);
  }

  protected count(rows: { status: string; count: number }[], status: string): number {
    return rows.find((row) => row.status === status)?.count ?? 0;
  }

  protected currency(amount: string, currency: string): string {
    return moneyLabel(amount, currency, this.locale);
  }
}

function analyticsError(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    if (error.status === 404 && error.error?.code !== 'RESOURCE_NOT_FOUND') {
      return 'Analytics endpoints are missing from the running API. Load the current backend build and try again.';
    }
    if (error.status === 400) {
      return 'Check the analytics filters and date range, then try again.';
    }
  }
  return dealError(error);
}
