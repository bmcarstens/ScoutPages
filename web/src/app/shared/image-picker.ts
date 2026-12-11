import { Component, ElementRef, computed, inject, input, output, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, errorText } from '../core/api';
import { acceptImages, isImage } from '../core/files';
import { DocThumb } from './doc-thumb';
import type { PickerDoc } from './document-picker';

/**
 * Chooses an image to put in a post's or event's text: upload a new one, or pick one already attached (listed first)
 * or, for Content Writers and Event Managers, one from the document library.
 */
@Component({
  selector: 'app-image-picker',
  imports: [FormsModule, DocThumb],
  template: `
  <dialog #dlg class="card picker" (close)="query.set('')">
    <div class="between"><h2 style="margin:0">Insert an image</h2><button type="button" class="small secondary" (click)="close()">Close</button></div>
    @if (err()) { <div class="error">{{ err() }}</div> }
    <div class="row" style="align-items:end;margin:.6rem 0">
      <label style="flex:1 1 220px;margin:0">Upload a new image
        <input type="file" [accept]="accept" [disabled]="uploading()" (change)="upload($any($event.target))"></label>
      <input type="search" style="flex:1 1 200px" placeholder="Search images" [ngModel]="query()" (ngModelChange)="query.set($event)" [ngModelOptions]="{ standalone: true }">
    </div>
    @if (uploading()) { <p class="small muted">Uploading…</p> }
    <div class="grid-wrap">
      @for (d of choices(); track d.id) {
        @if ($first && d.attached) { <h3 class="group">Attached</h3> }
        @if (!d.attached && ($first || choices()[$index - 1].attached)) { <h3 class="group">Library</h3> }
        <button type="button" class="tile" [title]="d.title || d.fileName || ''" (click)="pick(d)">
          <app-doc-thumb [docId]="d.id" [contentType]="d.contentType" [size]="96" />
          <span class="name small">{{ d.title || d.fileName }}</span>
        </button>
      } @empty { <p class="muted small">{{ loading() ? 'Loading…' : 'No images yet: upload one above.' }}</p> }
    </div>
  </dialog>`,
  styles: `
    .picker { max-width: 760px; width: 95vw; padding: 1rem; }
    .grid-wrap { display: flex; flex-wrap: wrap; gap: .5rem; max-height: 60vh; overflow: auto; align-content: flex-start; }
    .group { flex: 0 0 100%; margin: .4rem 0 0; font-size: .95rem; }
    .tile { display: flex; flex-direction: column; align-items: center; gap: .25rem; width: 112px; padding: .35rem;
      background: var(--card); color: var(--ink); border: 1px solid var(--line); }
    .tile:hover { border-color: var(--button-bg); }
    .name { max-width: 100%; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  `,
})
export class ImagePicker {
  private api = inject(Api);
  /** The post's or event's attachments (its images are offered first). */
  attached = input<PickerDoc[]>([]);
  /** Also offer images from the document library (Content Writers and Event Managers). */
  canBrowse = input(true);
  /** Upload new images as public (anyone with the link can open them). */
  uploadPublic = input(false);
  picked = output<PickerDoc>();

  dlg = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');
  library = signal<PickerDoc[] | null>(null);
  loading = signal(false);
  uploading = signal(false);
  query = signal('');
  err = signal('');
  accept = acceptImages;

  choices = computed(() => {
    const q = this.query().trim().toLowerCase();
    const match = (d: PickerDoc) => !q || `${d.title ?? ''} ${d.fileName ?? ''}`.toLowerCase().includes(q);
    const attached = this.attached().filter(d => isImage(d.contentType));
    const ids = new Set(attached.map(d => d.id));
    return [
      ...attached.filter(match).map(d => ({ ...d, attached: true })),
      ...(this.library() ?? []).filter(d => isImage(d.contentType) && !ids.has(d.id) && match(d)).map(d => ({ ...d, attached: false })),
    ];
  });

  async open() {
    this.err.set('');
    this.dlg().nativeElement.showModal();
    if (this.canBrowse() && this.library() == null) {
      this.loading.set(true);
      try { this.library.set(await this.api.get('/api/documents')); } catch (e) { this.err.set(errorText(e)); }
      finally { this.loading.set(false); }
    }
  }
  close() { this.dlg().nativeElement.close(); }

  pick(d: PickerDoc) {
    const { attached, ...doc } = d as PickerDoc & { attached?: boolean };
    this.picked.emit(doc);
    this.close();
  }

  async upload(input: HTMLInputElement) {
    const f = input.files?.[0];
    input.value = '';
    if (!f) return;
    this.uploading.set(true); this.err.set('');
    try {
      const d = await this.api.upload<PickerDoc>('/api/documents', f, this.uploadPublic() ? { title: f.name, isPublic: true, visibility: 1 } : { title: f.name });
      this.pick(d);
    } catch (e) { this.err.set(errorText(e)); }
    finally { this.uploading.set(false); }
  }
}
