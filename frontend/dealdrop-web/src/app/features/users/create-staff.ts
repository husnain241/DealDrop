import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { Router, RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import {
  matchingPassword,
  validateEmail,
  validateLength,
  validateName,
} from '../auth/account-validators';
import { StaffRegistration, UsersApi, userError, userRoles } from './users-api';

@Component({
  selector: 'app-create-staff',
  imports: [
    ReactiveFormsModule,
    RouterLink,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatProgressSpinnerModule,
  ],
  templateUrl: './create-staff.html',
  styleUrl: '../deals/deal-ui.scss',
  styles: `
    form {
      display: grid;
      max-width: 34rem;
      gap: 0.75rem;
    }
  `,
})
export class CreateStaff {
  private readonly api = inject(UsersApi);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly error = signal('');
  protected readonly pending = signal(false);
  protected readonly roles = userRoles.filter((option) => option.value !== 'Customer');
  protected readonly form = inject(FormBuilder).nonNullable.group({
    fullName: ['', validateName],
    email: ['', validateEmail],
    password: ['', validateLength(15)],
    confirmation: ['', [Validators.required, matchingPassword]],
    role: inject(FormBuilder).nonNullable.control<StaffRegistration['role']>('DealManager'),
  });

  protected submit(): void {
    if (this.pending()) return;
    this.form.controls.confirmation.updateValueAndValidity();
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    const { fullName, email, password, role } = this.form.getRawValue();
    this.pending.set(true);
    this.error.set('');
    this.api
      .createStaff({ fullName: fullName.trim(), email: email.trim(), password, role })
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.pending.set(false)),
      )
      .subscribe({
        next: (account) => {
          this.form.reset();
          void this.router.navigate(['/staff/users', account.id], {
            state: { staffCreated: true },
          });
        },
        error: (error: unknown) => this.error.set(userError(error)),
      });
  }
}
