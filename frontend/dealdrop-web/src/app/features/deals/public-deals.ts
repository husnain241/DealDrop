import { CurrencyPipe, DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ActivatedRoute, RouterLink } from '@angular/router';
import {
  BehaviorSubject,
  catchError,
  EMPTY,
  expand,
  map,
  Observable,
  switchMap,
  tap,
  timer,
} from 'rxjs';
import { Deal, DealApi, dealError } from './deal-api';
import { DealImage } from './deal-image';
import { countdownLabel, discount, refreshDelay } from './deal-rules';
import { DealStatus } from './deal-status';
import { CatalogSkeleton } from '../../shared/catalog-skeleton';
import { ReservePanel } from '../reservations/reserve-panel';
import { BrowseWaitlist } from '../waitlist/browse-waitlist';
import { WaitlistAction } from '../waitlist/waitlist-action';

interface BrowseRequest {
  id: string | null;
  page: number;
  pageSize: number;
}
interface BrowseView {
  deals: Deal[];
  total: number;
  serverTime: number;
}

@Component({
  selector: 'app-public-deals',
  imports: [
    CurrencyPipe,
    DatePipe,
    RouterLink,
    MatButtonModule,
    MatPaginatorModule,
    MatProgressSpinnerModule,
    CatalogSkeleton,
    DealImage,
    DealStatus,
    ReservePanel,
    WaitlistAction,
  ],
  providers: [BrowseWaitlist],
  templateUrl: './public-deals.html',
  styleUrls: ['./deal-ui.scss', './public-deals.scss'],
})
export class PublicDeals {
  private readonly api = inject(DealApi);
  private readonly route = inject(ActivatedRoute);
  protected readonly id = signal(this.route.snapshot.paramMap.get('id'));
  protected readonly page = signal(1);
  protected readonly pageSize = signal(12);
  protected readonly view = signal<BrowseView | null>(null);
  protected readonly statusFilter = signal('');
  protected readonly visibleDeals = computed(() => {
    const deals = this.view()?.deals ?? [];
    const status = this.statusFilter();
    return status && !this.id() ? deals.filter((deal) => deal.status === status) : deals;
  });
  protected readonly liveCount = computed(
    () => (this.view()?.deals ?? []).filter((deal) => deal.status === 'Live').length,
  );
  protected readonly upcomingCount = computed(
    () => (this.view()?.deals ?? []).filter((deal) => deal.status === 'Scheduled').length,
  );
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly now = signal(Date.now());
  protected readonly discount = discount;
  protected readonly countdown = countdownLabel;
  private clock = { time: Date.now(), origin: performance.now() };
  private readonly request = new BehaviorSubject<BrowseRequest>({
    id: this.id(),
    page: this.page(),
    pageSize: this.pageSize(),
  });

  constructor() {
    this.route.paramMap.pipe(takeUntilDestroyed()).subscribe((params) => {
      const id = params.get('id');
      if (id !== this.id()) {
        this.id.set(id);
        this.page.set(1);
        this.load();
      }
    });
    this.request
      .pipe(
        tap(() => {
          this.loading.set(true);
          this.error.set('');
          this.view.set(null);
        }),
        switchMap((request) =>
          this.fetch(request).pipe(
            expand((result) =>
              timer(refreshDelay(result.deals, this.now())).pipe(
                switchMap(() => this.fetch(request)),
              ),
            ),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((result) => {
        this.clock = { time: result.serverTime, origin: performance.now() };
        this.now.set(result.serverTime);
        this.view.set(result);
        this.loading.set(false);
      });
    timer(1000, 1000)
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.now.set(this.clock.time + performance.now() - this.clock.origin));
  }

  protected load(): void {
    this.request.next({ id: this.id(), page: this.page(), pageSize: this.pageSize() });
  }

  protected changePage(event: PageEvent): void {
    this.page.set(event.pageIndex + 1);
    this.pageSize.set(event.pageSize);
    this.load();
  }

  private fetch(request: BrowseRequest): Observable<BrowseView> {
    const result = request.id
      ? this.api.publicDeal(request.id).pipe(
          map(({ data, serverTime }) => {
            if (data.status === 'Draft' || data.status === 'Ended')
              throw new HttpErrorResponse({ status: 404 });
            return { deals: [data], total: 1, serverTime };
          }),
        )
      : this.api.listPublic(request.page, request.pageSize, true).pipe(
          map(({ data, serverTime }) => ({
            deals: data.items.filter(
              (deal) =>
                deal.status === 'Scheduled' || deal.status === 'Live' || deal.status === 'SoldOut',
            ),
            total: data.totalCount,
            serverTime,
          })),
        );
    return result.pipe(
      catchError((error: unknown) => {
        this.loading.set(false);
        this.view.set(null);
        this.error.set(dealError(error));
        return EMPTY;
      }),
    );
  }
}
