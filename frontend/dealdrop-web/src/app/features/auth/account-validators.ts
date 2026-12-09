import { AbstractControl } from '@angular/forms';

export function validateName({ value }: AbstractControl<string>) {
  const name = value.trim();
  return name && name.length <= 120 && !/\p{Cc}/u.test(name) ? null : { name: true };
}

export function validateEmail({ value }: AbstractControl<string>) {
  const email = value.trim();
  return email.length <= 254 && /^[^\s@]+@[^\s@]+$/u.test(email) ? null : { email: true };
}

export function validateLength(minimum: number) {
  return ({ value }: AbstractControl<string>) => {
    const length = Array.from(value).length;
    return length >= minimum && length <= 128 ? null : { passwordLength: true };
  };
}

export function matchingPassword(control: AbstractControl<string>) {
  const password = control.parent?.get('password')?.value;
  return password === undefined || control.value === password ? null : { mismatch: true };
}
