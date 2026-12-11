import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { BehaviorSubject, catchError, EMPTY, switchMap, tap } from 'rxjs';
import { RecordReference } from '../../shared/record-reference';
import { StatusBadge } from '../../shared/status-badge';
import { Page } from '../deals/deal-api';
import { WaitlistApi, WaitlistEntry, waitlistError } from './waitlist-api';
import { waitlistReason, waitlistTones } from './waitlist-display';

@Component({
  selector: 'app-staff-waitlist',
  imports: [
    DatePipe,
    MatButtonModule,
    MatPaginatorModule,
    MatProgressSpinnerModule,
    RecordReference,
    RouterLink,
    StatusBadge,
  ],
  templateUrl: './staff-waitlist.html',
  styleUrl: '../deals/deal-ui.scss',
})
export class StaffWaitlist {
  private readonly api = inject(WaitlistApi);
  private readonly route = inject(ActivatedRoute);
  private readonly request = new BehaviorSubject({ page: 1, pageSize: 20 });
  protected readonly id = signal(this.route.snapshot.paramMap.get('id')!);
  protected readonly result = signal<Page<WaitlistEntry> | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly tones = waitlistTones;
  protected readonly reason = waitlistReason;

  constructor() {
    this.route.paramMap
      .pipe(
        switchMap((params) => {
          this.id.set(params.get('id')!);
          this.request.next({ page: 1, pageSize: this.request.value.pageSize });
          return this.request.pipe(
            tap(() => {
              this.loading.set(true);
              this.error.set('');
              this.result.set(null);
            }),
            switchMap(({ page, pageSize }) =>
              this.api.staffList(this.id(), page, pageSize).pipe(
                catchError((error: unknown) => {
                  this.loading.set(false);
                  this.error.set(waitlistError(error));
                  return EMPTY;
                }),
              ),
            ),
          );
        }),
        takeUntilDestroyed(),
      )
      .subscribe(({ data }) => {
        this.result.set(data);
        this.loading.set(false);
      });
  }

  protected refresh(): void {
    this.request.next(this.request.value);
  }

  protected changePage(event: PageEvent): void {
    this.request.next({ page: event.pageIndex + 1, pageSize: event.pageSize });
  }
}
