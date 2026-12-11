import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { of, Subject } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { DealApi, StaffDeal } from './deal-api';
import { DealImage } from './deal-image';
import { PublicDeals } from './public-deals';
import { ScheduleAction } from './schedule-action';

const time = Date.parse('2026-12-08T10:00:00Z');
const item: StaffDeal = {
  createdByUserId: 'owner',
  createdAt: new Date(time).toISOString(),
  updatedAt: new Date(time).toISOString(),
  inventory: {
    dealId: 'sample',
    totalStock: 2,
    availableStock: 2,
    heldStock: 0,
    soldStock: 0,
    updatedAt: new Date(time).toISOString(),
  },
  deal: {
    id: 'sample',
    title: 'Travel mug',
    description: 'Steel mug',
    originalPrice: 30,
    dealPrice: 15,
    currency: 'USD',
    imageUrl: 'https://example.test/mug.png',
    availableStock: 2,
    status: 'Draft',
    goLiveAt: new Date(time + 65_000).toISOString(),
    endAt: new Date(time + 120_000).toISOString(),
    customerLimit: 2,
    holdDurationSeconds: 300,
  },
};

describe('Deal pages', () => {
  it('browses eligible cards with server-time countdown and excludes Draft payloads', async () => {
    const listPublic = vi.fn(() =>
      of({
        serverTime: time,
        data: {
          items: [
            { ...item.deal, status: 'Scheduled' },
            { ...item.deal, id: 'hidden', title: 'Hidden draft' },
          ],
          page: 1,
          pageSize: 12,
          totalCount: 2,
        },
      }),
    );
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'deals', component: PublicDeals }]),
        { provide: DealApi, useValue: { listPublic } },
      ],
    });
    const harness = await RouterTestingHarness.create('/deals');
    expect(listPublic).toHaveBeenCalledWith(1, 12, true);
    const text = harness.routeNativeElement?.textContent;
    expect(text).toContain('Travel mug');
    expect(text).toContain('50% off');
    expect(text).toContain('Starts in 1m 5s');
    expect(text).not.toContain('Hidden draft');
    const filter = harness.routeNativeElement!.querySelector('select')!;
    filter.value = 'Live';
    filter.dispatchEvent(new Event('change'));
    harness.detectChanges();
    expect(harness.routeNativeElement?.textContent).toContain('Try another status or page.');
    expect(harness.routeNativeElement?.textContent).not.toContain('Travel mug');
    expect(listPublic).toHaveBeenCalledOnce();
  });

  it('confirms scheduling and blocks duplicate submissions until the API responds', () => {
    const response = new Subject<StaffDeal>();
    const schedule = vi.fn(() => response);
    TestBed.configureTestingModule({
      providers: [provideRouter([]), { provide: DealApi, useValue: { schedule } }],
    });
    const fixture = TestBed.createComponent(ScheduleAction);
    fixture.componentRef.setInput('item', item);
    fixture.detectChanges();
    const button = () => fixture.nativeElement.querySelector('button') as HTMLButtonElement;
    button().click();
    fixture.detectChanges();
    const dialog = document.querySelector('[role="dialog"]')!;
    const confirm = Array.from(dialog.querySelectorAll('button')).find(
      (control) => control.textContent.trim() === 'Confirm schedule',
    )!;
    expect(schedule).not.toHaveBeenCalled();
    confirm.click();
    confirm.click();
    expect(schedule).toHaveBeenCalledExactlyOnceWith('sample');
    const scheduled = vi.fn();
    fixture.componentInstance.scheduled.subscribe(scheduled);
    response.next({ ...item, deal: { ...item.deal, status: 'Scheduled' } });
    response.complete();
    fixture.detectChanges();
    expect(scheduled).toHaveBeenCalledOnce();
  });

  it('renders complete product images with object-fit contain and falls back safely for invalid sources', () => {
    const fixture = TestBed.createComponent(DealImage);
    fixture.componentRef.setInput('source', 'https://example.test/portrait-lamp.png');
    fixture.componentRef.setInput('title', 'Portrait lamp');
    fixture.detectChanges();

    const img = fixture.nativeElement.querySelector('img') as HTMLImageElement;
    expect(img).toBeTruthy();
    expect(img.getAttribute('alt')).toBe('Portrait lamp');
    expect(getComputedStyle(img).objectFit).toBe('contain');

    fixture.componentRef.setInput('source', 'javascript:alert(1)');
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('img')).toBeNull();
    expect(fixture.nativeElement.textContent).toContain('Image unavailable');
  });
});
