import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { DateAdapter, provideNativeDateAdapter } from '@angular/material/core';
import { MatDatepickerModule } from '@angular/material/datepicker';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatTimepickerModule } from '@angular/material/timepicker';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { catchError, EMPTY, finalize, of, switchMap } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { CreateDealInput, DealApi, dealError, StaffDeal } from './deal-api';
import { buildDealInput } from './deal-form-rules';
import { DealDateAdapter, localPickerValue } from './deal-date-time';
import { DealImage } from './deal-image';
import { localToUtc, staffActions } from './deal-rules';

@Component({
  selector: 'app-staff-deal-form',
  imports: [
    ReactiveFormsModule,
    RouterLink,
    MatButtonModule,
    MatDatepickerModule,
    MatFormFieldModule,
    MatInputModule,
    MatProgressSpinnerModule,
    MatTimepickerModule,
    DealImage,
  ],
  providers: [provideNativeDateAdapter(), { provide: DateAdapter, useClass: DealDateAdapter }],
  templateUrl: './staff-deal-form.html',
  styleUrls: ['./deal-ui.scss', './staff-deal-form.scss'],
})
export class StaffDealForm {
  private readonly api = inject(DealApi);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly id = signal(this.route.snapshot.paramMap.get('id'));
  protected readonly loading = signal(!!this.id());
  protected readonly pending = signal(false);
  protected readonly blocked = signal('');
  protected readonly error = signal('');
  protected readonly timeZone = Intl.DateTimeFormat().resolvedOptions().timeZone;
  private readonly original = signal<StaffDeal | null>(null);
  private readonly fb = inject(FormBuilder);
  protected readonly form = this.fb.group({
    title: this.fb.nonNullable.control('', Validators.required),
    description: this.fb.nonNullable.control('', Validators.required),
    imageUrl: this.fb.nonNullable.control('', Validators.required),
    originalPrice: this.fb.control<number | null>(null, Validators.required),
    dealPrice: this.fb.control<number | null>(null, Validators.required),
    currency: this.fb.nonNullable.control('', [
      Validators.required,
      Validators.pattern(/^[a-zA-Z]{3}$/),
    ]),
    totalStock: this.fb.control<number | null>(0),
    goLiveDate: this.fb.control<Date | null>(null, Validators.required),
    goLiveTime: this.fb.control<Date | null>(null, Validators.required),
    endDate: this.fb.control<Date | null>(null, Validators.required),
    endTime: this.fb.control<Date | null>(null, Validators.required),
    customerLimit: this.fb.control<number | null>(2, Validators.required),
    holdDurationSeconds: this.fb.control<number | null>(300, Validators.required),
  });
  protected readonly preview = toSignal(this.form.controls.imageUrl.valueChanges, {
    initialValue: '',
  });

  constructor() {
    this.route.paramMap
      .pipe(
        switchMap((params) => {
          const id = params.get('id');
          this.id.set(id);
          this.original.set(null);
          this.loading.set(!!id);
          this.blocked.set('');
          this.error.set('');
          if (!id) return of(null);
          return this.api.staffDeal(id).pipe(
            catchError((error: unknown) => {
              this.loading.set(false);
              this.blocked.set(dealError(error));
              return EMPTY;
            }),
          );
        }),
        takeUntilDestroyed(),
      )
      .subscribe((result) => {
        this.loading.set(false);
        if (!result) {
          this.form.reset({ totalStock: 0, customerLimit: 2, holdDurationSeconds: 300 });
          return;
        }
        this.original.set(result);
        if (!staffActions(this.auth.user(), result).edit) {
          this.blocked.set('Only an eligible draft can be edited.');
        }
        const deal = result.deal;
        this.form.reset({
          ...deal,
          goLiveDate: new Date(deal.goLiveAt),
          goLiveTime: new Date(deal.goLiveAt),
          endDate: new Date(deal.endAt),
          endTime: new Date(deal.endAt),
        });
      });
  }

  protected get scheduleError(): string {
    const fields = this.form.controls;
    if (
      ![fields.goLiveDate, fields.goLiveTime, fields.endDate, fields.endTime].every(
        (field) => field.valid && field.touched,
      )
    )
      return '';
    const original = this.original()?.deal;
    const start = localToUtc(
      localPickerValue(fields.goLiveDate.value, fields.goLiveTime.value),
      original?.goLiveAt,
    );
    const end = localToUtc(
      localPickerValue(fields.endDate.value, fields.endTime.value),
      original?.endAt,
    );
    if (!start || !end) return 'Choose a date and time that exists in your time zone.';
    return Date.parse(end) <= Date.parse(start) ? 'End time must be after go-live time.' : '';
  }

  protected submit(): void {
    if (this.pending() || this.blocked() || this.loading()) return;
    this.error.set('');
    this.form.markAllAsTouched();
    const { goLiveDate, goLiveTime, endDate, endTime, ...values } = this.form.getRawValue();
    if (
      [
        this.form.controls.goLiveDate,
        this.form.controls.goLiveTime,
        this.form.controls.endDate,
        this.form.controls.endTime,
      ].some((field) => field.invalid) ||
      this.scheduleError
    )
      return;
    const result = buildDealInput(
      {
        ...values,
        goLiveAt: localPickerValue(goLiveDate, goLiveTime),
        endAt: localPickerValue(endDate, endTime),
      },
      this.original()?.deal,
    );
    if ('error' in result) {
      this.error.set(result.error);
      return;
    }
    const id = this.id();
    this.pending.set(true);
    const request = id
      ? this.api.edit(id, result.input)
      : this.api.create(result.input as CreateDealInput);
    request
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.pending.set(false)),
      )
      .subscribe({
        next: (item) =>
          void this.router.navigate(['/staff/deals', item.deal.id], {
            state: { dealNotice: id ? 'Deal saved.' : 'Draft created.' },
          }),
        error: (error: unknown) => this.error.set(dealError(error)),
      });
  }
}
