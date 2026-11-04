import { Component, EventEmitter, Input, Output } from '@angular/core';

/** A dismissible error message. Announced to screen readers when it appears. */
@Component({
  selector: 'app-error-banner',
  standalone: true,
  template: `
    @if (message) {
      <div role="alert" class="mb-4 p-3 bg-rose-950/40 border border-rose-800/40 text-rose-300 rounded-xl text-xs flex justify-between items-start gap-4">
        <span>{{ message }}</span>
        <button type="button" (click)="dismissed.emit()" class="text-rose-400 hover:text-rose-200 font-bold shrink-0">Dismiss</button>
      </div>
    }
  `,
})
export class ErrorBannerComponent {
  @Input() message = '';
  @Output() dismissed = new EventEmitter<void>();
}
