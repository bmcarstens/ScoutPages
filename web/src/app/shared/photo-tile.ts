import { Component, inject, input } from '@angular/core';
import { Api } from '../core/api';

/**
 * A photo in a message or attachment list. A download button shows in its corner on hover (always on touch screens);
 * clicking the photo opens it full size in a dialog in this window, with a Download button.
 */
@Component({
  selector: 'app-photo',
  template: `
  <span class="photo-tile">
    <img [src]="src()" [alt]="name() || 'photo'" [title]="(name() || 'Photo') + ' (click to view)'" [style.max-height]="maxHeight()" (click)="dlg.showModal()">
    <button type="button" class="photo-dl" title="Download" aria-label="Download" (click)="download($event)">
      <svg viewBox="0 0 24 24" width="18" height="18" aria-hidden="true"><path fill="currentColor" d="M11 3h2v9.6l3.3-3.3 1.4 1.4L12 16.4 6.3 10.7l1.4-1.4L11 12.6zM5 18h14v2H5z"/></svg>
    </button>
  </span>
  <dialog #dlg class="photo-modal" (click)="$event.target === dlg && dlg.close()">
    <div class="photo-bar">
      <span class="photo-name">{{ name() || 'Photo' }}</span>
      <button type="button" class="small" (click)="download($event)">Download</button>
      <button type="button" class="small secondary" (click)="dlg.close()">Close</button>
    </div>
    <img [src]="src()" [alt]="name() || 'photo'">
  </dialog>`,
  styles: `
    :host { display: inline-block; max-width: 100%; vertical-align: top; }
    .photo-tile { position: relative; display: inline-block; max-width: 100%; }
    .photo-tile img { display: block; max-width: 100%; border-radius: 8px; cursor: zoom-in; object-fit: contain; }
    .photo-dl { position: absolute; top: 6px; right: 6px; display: flex; align-items: center; justify-content: center; width: 32px; height: 32px;
      padding: 0; border: 0; border-radius: 50%; background: rgba(0,0,0,.6); color: #fff; cursor: pointer; opacity: 0; transition: opacity .15s; }
    .photo-tile:hover .photo-dl, .photo-dl:focus-visible { opacity: 1; }
    @media (hover: none) { .photo-dl { opacity: .85; } }
    .photo-modal { padding: 0; border: 0; border-radius: 10px; max-width: 95vw; max-height: 95vh; background: #111; overflow: hidden; }
    .photo-modal::backdrop { background: rgba(0,0,0,.75); }
    .photo-bar { display: flex; align-items: center; gap: .5rem; padding: .5rem .75rem; background: #222; color: #eee; }
    .photo-name { flex: 1; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .photo-modal img { display: block; max-width: 95vw; max-height: calc(95vh - 3rem); margin: auto; object-fit: contain; }
  `,
})
export class PhotoTile {
  private api = inject(Api);
  /** The document id (to download it with its file name). */
  docId = input.required<number>();
  /** The image, already loaded (an object URL). */
  src = input.required<string>();
  name = input<string | null | undefined>('');
  maxHeight = input('260px');

  download(e: Event) {
    e.stopPropagation();
    this.api.download(`/api/documents/${this.docId()}`).catch(() => {});
  }
}
