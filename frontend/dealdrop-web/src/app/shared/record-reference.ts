import { Clipboard } from '@angular/cdk/clipboard';
import { Component, computed, inject, input, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';

export function shortReference(id: string): string {
  return id.slice(0, 8).toUpperCase();
}

@Component({
  selector: 'app-record-reference',
  imports: [MatButtonModule],
  template: `
    <span class="reference">{{ reference() }}</span>
    @if (copyable()) {
      <button mat-button type="button" [attr.aria-label]="'Copy full ' + entity() + ' ID'" (click)="copy()">
        Copy ID
      </button>
      @if (copiedId() === id()) {
        <span role="status">Copied.</span>
      }
      @if (fallbackId() === id()) {
        <code tabindex="0" [attr.aria-label]="'Full ' + entity() + ' ID'">{{ id() }}</code>
      }
    }
  `,
  styles: `
    :host { display: inline-flex; align-items: center; flex-wrap: wrap; gap: 0.375rem; }
    .reference { font-variant-numeric: tabular-nums; overflow-wrap: anywhere; }
    code { overflow-wrap: anywhere; }
  `,
})
export class RecordReference {
  readonly id = input.required<string>();
  readonly entity = input.required<string>();
  readonly copyable = input(false);
  private readonly clipboard = inject(Clipboard);
  protected readonly reference = computed(() => shortReference(this.id()));
  protected readonly copiedId = signal<string | null>(null);
  protected readonly fallbackId = signal<string | null>(null);

  protected copy(): void {
    const id = this.id();
    const copied = this.clipboard.copy(id);
    this.copiedId.set(copied ? id : null);
    this.fallbackId.set(copied ? null : id);
  }
}
