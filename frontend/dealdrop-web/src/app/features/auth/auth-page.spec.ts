import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter, Router } from '@angular/router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { AuthPage } from './auth-page';
import { AuthService } from './auth.service';

describe('Authentication forms', () => {
  const route = {
    snapshot: { data: { registration: true }, queryParamMap: convertToParamMap({}) },
  };
  const register = vi.fn();
  const login = vi.fn();
  let fixture: ComponentFixture<AuthPage>;

  beforeEach(() => {
    route.snapshot.data.registration = true;
    register.mockReset();
    login.mockReset();
    TestBed.configureTestingModule({
      imports: [AuthPage],
      providers: [
        provideRouter([{ path: '**', component: AuthPage }]),
        { provide: ActivatedRoute, useValue: route },
        { provide: AuthService, useValue: { register, login } },
      ],
    });
  });

  function render() {
    fixture = TestBed.createComponent(AuthPage);
    fixture.detectChanges();
  }

  function fill(name: string, value: string) {
    const input: HTMLInputElement = fixture.nativeElement.querySelector(
      '[formControlName="' + name + '"]',
    );
    input.value = value;
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  }

  function submit() {
    fixture.nativeElement
      .querySelector('form')
      .dispatchEvent(new Event('submit', { cancelable: true }));
    fixture.detectChanges();
  }

  it('rejects short and mismatched registration passwords and sends no role or confirmation', async () => {
    register.mockResolvedValue(undefined);
    const router = TestBed.inject(Router);
    const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    render();
    fill('fullName', 'Sample Customer');
    fill('email', 'sample@example.test');
    fill('password', 'short');
    fill('confirmation', 'different');
    submit();
    expect(register).not.toHaveBeenCalled();
    expect(fixture.nativeElement.textContent).toContain('The passwords must match.');
    fill('password', 'A synthetic passphrase');
    fill('confirmation', 'A synthetic passphrase');
    submit();
    await fixture.whenStable();
    expect(register).toHaveBeenCalledWith({
      fullName: 'Sample Customer',
      email: 'sample@example.test',
      password: 'A synthetic passphrase',
    });
    expect(navigate).toHaveBeenCalledWith(['/login'], {
      queryParams: { registered: true },
      replaceUrl: true,
    });
  });

  it('rejects invalid email, prevents duplicate submissions and shows the rate-limit error', async () => {
    route.snapshot.data.registration = false;
    let reject!: (error: unknown) => void;
    login.mockImplementation(() => new Promise((_resolve, fail) => (reject = fail)));
    render();
    fill('email', 'invalid');
    fill('password', 'example-password');
    submit();
    expect(login).not.toHaveBeenCalled();
    fill('email', 'sample@example.test');
    submit();
    submit();
    expect(login).toHaveBeenCalledTimes(1);
    reject(new HttpErrorResponse({ status: 429 }));
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[role="alert"]').textContent).toContain(
      'Too many attempts',
    );
  });
});
