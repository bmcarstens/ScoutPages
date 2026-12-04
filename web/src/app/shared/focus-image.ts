import { Component, OnDestroy, effect, inject, input, signal, untracked } from '@angular/core';
import { Api } from '../core/api';

/**
 * A post's or event's focus image. Wide images (about 4:3 or wider) become a full-width header; square and tall
 * ones sit on the right with the text wrapping beside them. On narrow screens both are full width.
 * Put it before the text, inside an element with class "focus-wrap" so later content clears the float.
 */
@Component({
  selector: 'app-focus-image',
  host: {
    '[class.focus-header]': 'loaded() && !side()',
    '[class.focus-side]': 'loaded() && side()',
    '[class.compact]': 'compact()',
  },
  template: `
  @if (src(); as s) {
    <img [src]="s" [alt]="alt()" (load)="measure($event)" (click)="clickable() && open()" [title]="clickable() ? 'Open full size' : ''"
      [style.cursor]="clickable() ? 'zoom-in' : 'inherit'">
  }`,
})
export class FocusImage implements OnDestroy {
  private api = inject(Api);
  docId = input<number | null | undefined>(null);
  alt = input('');
  /** Smaller, for lists. */
  compact = input(false);
  /** In lists the click opens the post/event instead of the image. */
  clickable = input(true);
  src = signal<string | null>(null);
  loaded = signal(false);
  side = signal(false);

  constructor() {
    // Only the document id is tracked: reading src here would re-run the effect every time the image loads.
    effect(() => {
      const id = this.docId();
      untracked(() => {
        this.release();
        if (id) this.api.imageUrl(id).then(u => this.src.set(u)).catch(() => {});
      });
    });
  }

  measure(e: Event) {
    const img = e.target as HTMLImageElement;
    this.side.set(img.naturalWidth / Math.max(1, img.naturalHeight) < 1.3);
    this.loaded.set(true);
  }

  open() { const id = this.docId(); if (id) this.api.openDocument(id, 'image/jpeg').catch(() => {}); }

  private release() { if (this.src()) URL.revokeObjectURL(this.src()!); this.src.set(null); this.loaded.set(false); }

  ngOnDestroy() { this.release(); }
}
