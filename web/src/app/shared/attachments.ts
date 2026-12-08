import { Component, OnDestroy, computed, effect, inject, input, signal } from '@angular/core';
import { Api } from '../core/api';
import { Attachment, attachmentId, fileIcon, isImage } from '../core/files';
import { PhotoTile } from './photo-tile';

/**
 * Attached documents: images are shown inline (click to view full size here, or download from the corner); PDFs open in a popup;
 * every other type downloads.
 */
@Component({
  selector: 'app-attachments',
  imports: [PhotoTile],
  template: `
  @if (images().length) {
    <div class="attach-images">
      @for (d of images(); track key(d)) {
        @if (urls()[key(d)]; as src) {
          <app-photo [docId]="key(d)" [src]="src" [name]="d.title || d.fileName" />
        } @else { <span class="muted small">Loading image…</span> }
      }
    </div>
  }
  @for (d of files(); track key(d)) {
    <div><a href="" (click)="$event.preventDefault(); open(d)">{{ icon(d.contentType) }} {{ d.title || d.fileName }}</a></div>
  }`,
  styles: `
    .attach-images { display: flex; flex-wrap: wrap; gap: .4rem; margin: .4rem 0; }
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
