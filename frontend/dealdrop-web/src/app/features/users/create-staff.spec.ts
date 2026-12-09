import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { of } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { CreateStaff } from './create-staff';
import { UsersApi } from './users-api';

describe('Create staff account', () => {
  it('requires the password policy and confirmation before sending a staff request', () => {
    const createStaff = vi.fn(() => of({ id: 'staff-id' }));
    TestBed.configureTestingModule({
      providers: [provideRouter([]), { provide: UsersApi, useValue: { createStaff } }],
    });
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    const fixture = TestBed.createComponent(CreateStaff);
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    const enter = (name: string, value: string) => {
      const input = root.querySelector<HTMLInputElement>('input[formcontrolname="' + name + '"]')!;
      input.value = value;
      input.dispatchEvent(new Event('input', { bubbles: true }));
    };
    const submit = () => root.querySelector('form')!.dispatchEvent(new Event('submit'));
    enter('fullName', ' Staff Member ');
    enter('email', 'staff@example.test');
    enter('password', 'short');
    enter('confirmation', 'short');
    submit();
    expect(createStaff).not.toHaveBeenCalled();

    const password = 'fixture-password-52';
    enter('password', password);
    submit();
    expect(createStaff).not.toHaveBeenCalled();

    enter('confirmation', password);
    submit();
    expect(createStaff).toHaveBeenCalledExactlyOnceWith({
      fullName: 'Staff Member',
      email: 'staff@example.test',
      role: 'DealManager',
      password,
    });
    expect(navigate).toHaveBeenCalledWith(['/staff/users', 'staff-id'], {
      state: { staffCreated: true },
    });
    expect(root.querySelector<HTMLInputElement>('input[formcontrolname="password"]')!.value).toBe(
      '',
    );
  });
});
