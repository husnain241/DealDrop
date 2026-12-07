import { Component, inject, signal } from '@angular/core';
import { AbstractControl, FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { authError } from './auth-errors';
import { loginDestination } from './auth.guards';
import { AuthService } from './auth.service';

@Component({
  selector: 'app-auth-page',
  imports: [
    ReactiveFormsModule,
    RouterLink,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatProgressSpinnerModule,
  ],
  templateUrl: './auth-page.html',
  styleUrl: './auth-page.scss',
})
export class AuthPage {
  private readonly auth = inject(AuthService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  protected readonly registration = this.route.snapshot.data['registration'] === true;
  protected readonly registered = this.route.snapshot.queryParamMap.get('registered') === 'true';
  protected readonly unavailable = this.route.snapshot.queryParamMap.get('unavailable') === 'true';
  protected readonly toggle = (visible: boolean) => !visible;
  protected readonly revealPassword = signal(false);
  protected readonly pending = signal(false);
  protected readonly error = signal('');
  protected readonly form = inject(FormBuilder).nonNullable.group({
    fullName: ['', this.registration ? [validateName] : []],
    email: ['', [validateEmail]],
    password: ['', [validateLength(this.registration ? 15 : 1)]],
    confirmation: ['', this.registration ? [Validators.required, matchingPassword] : []],
  });

  protected async submit(): Promise<void> {
    if (this.pending()) return;
    this.form.controls.confirmation.updateValueAndValidity();
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.error.set('');
    this.pending.set(true);
    const { fullName, email, password } = this.form.getRawValue();
    try {
      if (this.registration) {
        await this.auth.register({ fullName: fullName.trim(), email: email.trim(), password });
        await this.router.navigate(['/login'], {
          queryParams: { registered: true },
          replaceUrl: true,
        });
      } else {
        const user = await this.auth.login({ email: email.trim(), password });
        await this.router.navigateByUrl(
          loginDestination(
            this.router,
            user.role,
            this.route.snapshot.queryParamMap.get('returnUrl'),
          ),
          { replaceUrl: true },
        );
      }
    } catch (error) {
      this.error.set(authError(error, this.registration ? 'register' : 'login'));
    } finally {
      this.pending.set(false);
    }
  }
}

function validateName({ value }: AbstractControl<string>) {
  const name = value.trim();
  return name && name.length <= 120 && !/\p{Cc}/u.test(name) ? null : { name: true };
}

function validateEmail({ value }: AbstractControl<string>) {
  const email = value.trim();
  return email.length <= 254 && /^[^\s@]+@[^\s@]+$/u.test(email) ? null : { email: true };
}

function validateLength(minimum: number) {
  return ({ value }: AbstractControl<string>) => {
    const length = Array.from(value).length;
    return length >= minimum && length <= 128 ? null : { passwordLength: true };
  };
}

function matchingPassword(control: AbstractControl<string>) {
  const password = control.parent?.get('password')?.value;
  return password === undefined || control.value === password ? null : { mismatch: true };
}
