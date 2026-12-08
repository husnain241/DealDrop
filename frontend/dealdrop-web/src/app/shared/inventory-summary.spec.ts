import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { InventorySummary } from './inventory-summary';

describe('InventorySummary', () => {
  it('presents server totals and distribution as labeled values', () => {
    const fixture = TestBed.createComponent(InventorySummary);
    fixture.componentRef.setInput('stock', {
      totalStock: 10,
      availableStock: 6,
      heldStock: 3,
      soldStock: 1,
    });
    fixture.detectChanges();
    const element: HTMLElement = fixture.nativeElement;
    expect(Array.from(element.querySelectorAll('dd'), ({ textContent }) => textContent)).toEqual([
      '10',
      '6',
      '3',
      '1',
    ]);
    const bar = element.querySelector('[role="img"]');
    expect(bar?.getAttribute('aria-label')).toContain('6 available, 3 held, 1 sold');
    expect(bar?.querySelector<HTMLElement>('.held')?.style.flexGrow).toBe('3');
  });

  it('keeps zero balances visible without rendering an empty distribution bar', () => {
    const fixture = TestBed.createComponent(InventorySummary);
    fixture.componentRef.setInput('stock', {
      totalStock: 0,
      availableStock: 0,
      heldStock: 0,
      soldStock: 0,
    });
    fixture.detectChanges();
    const element: HTMLElement = fixture.nativeElement;
    expect(Array.from(element.querySelectorAll('dd'), ({ textContent }) => textContent)).toEqual([
      '0',
      '0',
      '0',
      '0',
    ]);
    expect(element.querySelector('[role="img"]')).toBeNull();
  });
});
