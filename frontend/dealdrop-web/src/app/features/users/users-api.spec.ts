import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { AuthService } from '../auth/auth.service';
import { UsersApi, userError } from './users-api';

describe('Admin users API', () => {
  const csrf = vi.fn(async () => {});
  const clearSession = vi.fn();
  const path = '/api/v1/users';
  const account = {
    id: 'user-id',
    fullName: 'Sample Account',
    email: 'sample@example.test',
    role: 'DealManager',
    isActive: true,
  };
  let api: UsersApi;
  let http: HttpTestingController;

  beforeEach(() => {
    csrf.mockClear();
    clearSession.mockClear();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        {
          provide: AuthService,
          useValue: { csrf, clearSession, state: signal({ status: 'unauthenticated' }) },
        },
      ],
    });
    api = TestBed.inject(UsersApi);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('reads the existing list and detail routes and sends the inactive filter', async () => {
    const page = firstValueFrom(
      api.list({ page: 2, pageSize: 20, role: 'DealManager', isActive: false }),
    );
    const list = http.expectOne((request) => request.url === path);
    expect(list.request.params.keys()).toEqual(['page', 'pageSize', 'role', 'isActive']);
    expect(list.request.params.get('page')).toBe('2');
    expect(list.request.params.get('pageSize')).toBe('20');
    expect(list.request.params.get('role')).toBe('DealManager');
    expect(list.request.params.get('isActive')).toBe('false');
    list.flush({ items: [], page: 2, pageSize: 20, totalCount: 20 });
    expect((await page).totalCount).toBe(20);
    const detail = firstValueFrom(api.get(account.id));
    http.expectOne({ url: path + '/user-id', method: 'GET' }).flush(account);
    expect(await detail).toEqual(account);
    expect(csrf).not.toHaveBeenCalled();
  });

  it('bootstraps CSRF before each mutation and uses the backend request body', async () => {
    const staff = {
      fullName: account.fullName,
      email: account.email,
      role: 'DealManager' as const,
      password: 'fixture-password-52',
    };
    const scenarios = [
      { call: () => api.createStaff(staff), url: path + '/staff', method: 'POST', body: staff },
      {
        call: () => api.setRole(account.id, 'Customer'),
        url: path + '/user-id/role',
        method: 'PATCH',
        body: { role: 'Customer' },
      },
      {
        call: () => api.setStatus(account.id, false),
        url: path + '/user-id/status',
        method: 'PATCH',
        body: { isActive: false },
      },
      {
        call: () => api.setStatus(account.id, true),
        url: path + '/user-id/status',
        method: 'PATCH',
        body: { isActive: true },
      },
    ];
    for (const { call, url, method, body } of scenarios) {
      const pending = firstValueFrom(call());
      http.expectNone(url);
      await Promise.resolve();
      const request = http.expectOne({ url, method });
      expect(request.request.body).toEqual(body);
      request.flush(account);
      await pending;
    }
    expect(csrf).toHaveBeenCalledTimes(4);
  });

  it('clears and redirects a revoked session', async () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    const pending = firstValueFrom(api.get(account.id));
    const rejected = expect(pending).rejects.toMatchObject({ status: 401 });
    http.expectOne(path + '/user-id').flush(null, { status: 401, statusText: 'Unauthorized' });
    await rejected;
    expect(clearSession).toHaveBeenCalledOnce();
    expect(navigate).toHaveBeenCalledWith(
      ['/login'],
      expect.objectContaining({ replaceUrl: true }),
    );
  });

  it('uses the problem title for last active Admin protection', () => {
    const title = 'At least one active Admin must remain.';
    expect(
      userError(
        new HttpErrorResponse({ status: 409, error: { code: 'ADMIN_STATE_CONFLICT', title } }),
      ),
    ).toBe(title);
  });
});
