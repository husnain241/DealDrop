import { Clipboard } from '@angular/cdk/clipboard';
import { TestBed } from '@angular/core/testing';
import { describe, expect, it, vi } from 'vitest';
import { RecordReference } from './record-reference';

describe('Record reference', () => {
  it('renders a short reference and copies the full original identifier', () => {
    const copy = vi.fn(() => true);
    TestBed.configureTestingModule({ providers: [{ provide: Clipboard, useValue: { copy } }] });
    const fixture = TestBed.createComponent(RecordReference);
    const id = '4b590fcb-d24f-4718-bc2d-19216178da9a';
    fixture.componentRef.setInput('id', id);
    fixture.componentRef.setInput('entity', 'order');
    fixture.componentRef.setInput('copyable', true);
    fixture.detectChanges();
    const element: HTMLElement = fixture.nativeElement;
    expect(element.textContent).toContain('4B590FCB');
    expect(element.textContent).not.toContain(id);
    element.querySelector<HTMLButtonElement>('button[aria-label="Copy full order ID"]')!.click();
    fixture.detectChanges();
    expect(copy).toHaveBeenCalledExactlyOnceWith(id);
    expect(element.querySelector('[role="status"]')?.textContent?.trim()).toBe('Copied.');
  });
});
