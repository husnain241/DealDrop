import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { BehaviorSubject, catchError, EMPTY, switchMap, tap } from 'rxjs';
import { DealApi, dealError, LedgerEntry, Page } from './deal-api';

@Component({
  selector: 'app-staff-ledger',
  imports: [DatePipe, RouterLink, MatButtonModule, MatPaginatorModule, MatProgressSpinnerModule],
  templateUrl: './staff-ledger.html',
  styleUrls: ['./deal-ui.scss'],
  styles: `
    .ledger-entry {
      display: grid;
      gap: 0.8rem;
    }
    .ledger-entry p {
      overflow-wrap: anywhere;
      white-space: pre-wrap;
    }
  `,
})
export class StaffLedger {
  private readonly api = inject(DealApi);
  private readonly route = inject(ActivatedRoute);
  protected readonly id = signal(this.route.snapshot.paramMap.get('id')!);
  protected readonly result = signal<Page<LedgerEntry> | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  private readonly paging = new BehaviorSubject({ page: 1, pageSize: 20 });

  constructor() {
    this.route.paramMap.pipe(takeUntilDestroyed()).subscribe((params) => {
      const id = params.get('id')!;
      if (id !== this.id()) {
        this.id.set(id);
        this.paging.next({ page: 1, pageSize: this.paging.value.pageSize });
      }
    });
    this.paging
      .pipe(
        tap(() => {
          this.loading.set(true);
          this.error.set('');
        }),
        switchMap(({ page, pageSize }) =>
          this.api.ledger(this.id(), page, pageSize).pipe(
            catchError((error: unknown) => {
              this.loading.set(false);
              this.result.set(null);
              this.error.set(dealError(error));
              return EMPTY;
            }),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((result) => {
        this.result.set(result);
        this.loading.set(false);
      });
  }

  protected changePage(event: PageEvent): void {
    this.paging.next({ page: event.pageIndex + 1, pageSize: event.pageSize });
  }

  protected refresh(): void {
    this.paging.next(this.paging.value);
  }

  protected delta(value: number): string {
    return value > 0 ? '+' + value : String(value);
  }
}
