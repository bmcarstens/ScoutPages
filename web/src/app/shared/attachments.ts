import { Component, OnDestroy, computed, effect, inject, input, signal } from '@angular/core';
import { Api } from '../core/api';
import { Attachment, attachmentId, fileIcon, isImage } from '../core/files';

/**
 * Attached documents: images are shown inline (click to open full size in a popup); PDFs open in a popup;
 * every other type downloads.
 */
@Component({
  selector: 'app-attachments',
  template: `
  @if (images().length) {
    <div class="attach-images">
      @for (d of images(); track key(d)) {
        @if (urls()[key(d)]; as src) {
          <img [src]="src" [alt]="d.title || d.fileName || 'image'" [title]="(d.title || d.fileName) + ' (click to open)'" (click)="open(d)">
        } @else { <span class="muted small">Loading image…</span> }
      }
    </div>
  }
  @for (d of files(); track key(d)) {
    <div><a href="" (click)="$event.preventDefault(); open(d)">{{ icon(d.contentType) }} {{ d.title || d.fileName }}</a></div>
  }`,
  styles: `
    .attach-images { display: flex; flex-wrap: wrap; gap: .4rem; margin: .4rem 0; }
    .attach-images img { max-width: 100%; max-height: 260px; border-radius: 8px; cursor: zoom-in; object-fit: contain; }
  `,
})
export class Attachments implements OnDestroy {
  private api = inject(Api);
  docs = input<Attachment[] | null | undefined>([]);
  images = computed(() => (this.docs() ?? []).filter(d => isImage(d.contentType)));
  files = computed(() => (this.docs() ?? []).filter(d => !isImage(d.contentType)));
  urls = signal<Record<number, string>>({});
  key = attachmentId;
  icon = fileIcon;

  constructor() {
    effect(() => {
      for (const d of this.images()) {
        const id = attachmentId(d);
        if (this.urls()[id]) continue;
        this.api.imageUrl(id).then(u => this.urls.update(x => ({ ...x, [id]: u }))).catch(() => {});
      }
    });
  }

  ngOnDestroy() { Object.values(this.urls()).forEach(u => URL.revokeObjectURL(u)); }

  open(d: Attachment) { this.api.openDocument(attachmentId(d), d.contentType).catch(() => {}); }
}
