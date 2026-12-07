import { describe, expect, it } from 'vitest';
import { Account } from '../auth/auth.service';
import { Deal, Inventory, StaffDeal } from './deal-api';
import { adjustmentError, buildDealInput, DealFormValue } from './deal-form-rules';
import {
  countdownLabel,
  localInputValue,
  localToUtc,
  refreshDelay,
  safeImageUrl,
  staffActions,
} from './deal-rules';

const draft: DealFormValue = {
  title: 'Travel mug',
  description: 'Steel',
  imageUrl: 'https://example.test/mug.png',
  originalPrice: 35,
  dealPrice: 19.99,
  currency: 'usd',
  totalStock: 0,
  goLiveAt: '2026-12-09T10:00',
  endAt: '2026-12-09T11:00',
  customerLimit: 2,
  holdDurationSeconds: 300,
};

const inventory: Inventory = {
  dealId: 'sample',
  totalStock: 10,
  availableStock: 6,
  heldStock: 3,
  soldStock: 1,
  updatedAt: '2026-12-08T10:00:00Z',
};

function deal(status: Deal['status']): Deal {
  return {
    title: draft.title,
    description: draft.description,
    imageUrl: draft.imageUrl,
    originalPrice: 35,
    dealPrice: 19.99,
    currency: 'USD',
    customerLimit: 2,
    holdDurationSeconds: 300,
    goLiveAt: '2026-12-09T10:00:00.123456Z',
    endAt: '2026-12-09T11:00:00.123456Z',
    id: inventory.dealId,
    availableStock: 6,
    status,
  };
}

describe('Deal workflow rules', () => {
  it('converts valid local input to UTC and rejects rolled-over or non-local dates', () => {
    expect(localToUtc('2026-12-09T10:00')).toBe(new Date(2026, 11, 9, 10).toISOString());
    expect(localToUtc('2026-02-31T10:00')).toBeNull();
    expect(localToUtc('2026-12-09T10:00Z')).toBeNull();
  });

  it('creates with zero initial stock and preserves exact server times during unchanged edits', () => {
    expect(buildDealInput(draft)).toMatchObject({ input: { totalStock: 0, currency: 'USD' } });
    const original = deal('Draft');
    const edited = buildDealInput(
      {
        ...draft,
        title: 'Updated mug',
        goLiveAt: localInputValue(original.goLiveAt),
        endAt: localInputValue(original.endAt),
      },
      original,
    );
    expect(edited).toMatchObject({
      input: {
        title: 'Updated mug',
        goLiveAt: original.goLiveAt,
        endAt: original.endAt,
      },
    });
    expect(edited).not.toMatchObject({ input: { totalStock: 0 } });
  });

  it.each([
    { title: ' ' },
    { description: 'x'.repeat(4001) },
    { imageUrl: 'javascript:alert(1)' },
    { imageUrl: 'https://u:p@example.test/img' },
    { dealPrice: 35 },
    { dealPrice: 1.001 },
    { currency: 'US' },
    { endAt: draft.goLiveAt },
    { customerLimit: 1.5 },
    { holdDurationSeconds: 0 },
    { totalStock: -1 },
  ])('rejects invalid draft data %j', (change) => {
    expect(buildDealInput({ ...draft, ...change })).toHaveProperty('error');
  });

  it('keeps unsafe or relative image URLs in the fallback', () => {
    expect(safeImageUrl('https://example.test/a.png')).toBe('https://example.test/a.png');
    for (const value of [
      '//example.test/image',
      '/image.svg',
      'data:image/png;base64,test',
      'https:example.test',
    ]) {
      expect(safeImageUrl(value)).toBeNull();
    }
  });

  it('exposes draft actions to the owner or an Admin and excludes stock changes after ending', () => {
    const staff: StaffDeal = {
      deal: deal('Draft'),
      createdByUserId: 'owner',
      createdAt: inventory.updatedAt,
      updatedAt: inventory.updatedAt,
      inventory,
    };
    const user: Account = {
      id: 'owner',
      fullName: 'Owner',
      role: 'DealManager',
      email: 'owner@example.test',
      isActive: true,
    };
    expect(staffActions(user, staff)).toEqual({ edit: true, schedule: true, adjust: false });
    expect(staffActions({ ...user, role: 'Customer' }, staff).edit).toBe(false);
    expect(staffActions({ ...user, id: 'different' }, staff).schedule).toBe(false);
    expect(staffActions({ ...user, role: 'Admin' }, staff).adjust).toBe(true);
    expect(staffActions({ ...user, role: 'Admin' }, { ...staff, deal: deal('Ended') })).toEqual({
      edit: false,
      schedule: false,
      adjust: false,
    });
    expect(staffActions(user, { ...staff, deal: deal('Scheduled') }).edit).toBe(false);
  });

  it('uses the available balance and rejects empty reasons, fractional changes and zero', () => {
    expect(adjustmentError(-6, 'Count correction', inventory)).toBeNull();
    expect(adjustmentError(-7, 'Count correction', inventory)).toContain('more stock');
    expect(adjustmentError(1, ' ', inventory)).toContain('reason');
    expect(adjustmentError(1.5, 'Count correction', inventory)).toContain('whole-number');
    expect(adjustmentError(0, 'Count correction', inventory)).toContain('nonzero');
  });

  it('counts down to start or end and requests server refresh at the boundary', () => {
    const upcoming = deal('Scheduled');
    expect(countdownLabel(upcoming, Date.parse(upcoming.goLiveAt) - 65_000)).toBe(
      'Starts in 1m 5s',
    );
    expect(countdownLabel(deal('Live'), Date.parse(upcoming.endAt) - 3_600_000)).toBe(
      'Ends in 1h 0m',
    );
    expect(countdownLabel(upcoming, Date.parse(upcoming.goLiveAt))).toBe('Checking availability…');
    expect(refreshDelay([upcoming], Date.parse(upcoming.goLiveAt) - 2500)).toBe(2500);
    expect(refreshDelay([upcoming], 0)).toBe(30_000);
  });
});
