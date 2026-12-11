import { Component, ElementRef, computed, inject, input, model, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, errorText } from '../core/api';
import { acceptDocuments, fileIcon, isImage } from '../core/files';
import { DocThumb } from './doc-thumb';

export interface PickerDoc { id: number; title?: string | null; fileName?: string | null; contentType?: string | null; isPublic?: boolean; dateCreated?: string; }

/**
 * Documents attached to a post or event: remove (unlink) attachments, mark an image as the focus image,
 * find existing documents in a search dialog, or upload new ones (public by default).
 */
@Component({
  selector: 'app-document-picker',
  imports: [FormsModule, DocThumb],
  template: `
  @if (err()) { <div class="error">{{ err() }}</div> }
  @for (d of attached(); track d.id) {
    <div class="between" style="gap:.5rem;padding:.25rem 0;border-bottom:1px solid var(--line)">
      <span class="title-row" style="flex:1 1 auto"><span style="display:inline-flex;align-items:center;gap:.5rem"><app-doc-thumb [docId]="d.id" [contentType]="d.contentType" [size]="32" />{{ d.title || d.fileName }}</span>
        <span class="badges">@if (d.isPublic) { <span class="badge" title="Public: visitors who aren't signed in can open it" aria-label="Public">📢</span> }</span></span>
      <span class="actions">
        @if (allowFocus() && isImage(d.contentType)) {
          <button type="button" class="small" [class.secondary]="focusId() !== d.id" [attr.aria-pressed]="focusId() === d.id"
            (click)="focusId.set(focusId() === d.id ? null : d.id)">{{ focusId() === d.id ? '★ Focus image' : '☆ Make focus image' }}</button>
        }
        <button type="button" class="small secondary" [title]="'Remove from this ' + kind() + ' (the document stays in the library)'" (click)="detach(d.id)">Remove</button>
      </span>
    </div>
  } @empty { <p class="muted small">No documents attached.</p> }

  <div class="row" style="margin-top:.6rem;align-items:center">
    @if (canPublish()) { <button type="button" class="secondary" style="flex:0 0 auto" (click)="openFinder()">Find existing…</button> }
    <label style="flex:1 1 220px;margin:0">Upload
      <input type="file" multiple [accept]="accept" [disabled]="uploading()" (change)="upload($any($event.target))"></label>
    @if (canPublish()) { <label class="check" style="flex:0 0 auto;margin:0"><input type="checkbox" [(ngModel)]="uploadPublic" [ngModelOptions]="{ standalone: true }">Public</label> }
  </div>
  <p class="small muted">{{ uploading() ? 'Uploading…' : (uploadPublic && canPublish() ? 'New uploads are public: anyone with the link can open them.' : 'New uploads are visible to whoever can see this ' + kind() + '.') }}
    {{ allowFocus() ? 'Mark an image as the focus image to show it as a header (wide) or beside the text (tall).' : '' }}</p>

  <dialog #finderDialog class="card" style="max-width:640px;width:95vw;padding:1rem" (close)="query.set('')">
    <div class="between"><h2 style="margin:0">Find a document</h2><button type="button" class="small secondary" (click)="finderDialog.close()">Close</button></div>
    <input type="search" placeholder="Search by title or file name" style="margin:.6rem 0" [ngModel]="query()" (ngModelChange)="query.set($event)" [ngModelOptions]="{ standalone: true }">
    <div style="max-height:55vh;overflow:auto">
      @for (d of matches(); track d.id) {
        <div class="between" style="gap:.5rem;padding:.3rem 0;border-bottom:1px solid var(--line)">
          <span style="display:inline-flex;align-items:center;gap:.5rem"><app-doc-thumb [docId]="d.id" [contentType]="d.contentType" [size]="32" /><span>{{ d.title || d.fileName }}</span> <span class="muted small">{{ d.title && d.fileName !== d.title ? d.fileName : '' }}</span></span>
          <button type="button" class="small" (click)="attach(d)">Attach</button>
        </div>
      } @empty { <p class="muted small">{{ loading() ? 'Loading…' : 'No matching documents.' }}</p> }
    </div>
  </dialog>`,
})
export class DocumentPicker {
  private api = inject(Api);
  ids = model<number[]>([]);
  focusId = model<number | null>(null);
  /** Documents already attached (from the post/event), so names show even if they aren't in the library list. */
  known = input<PickerDoc[]>([]);
  allowFocus = input(true);
  kind = input('post');
  /**
   * False for a member editing someone else's post or event: they attach only their own new uploads, which aren't
   * published (no library search, no Public option).
   */
  canPublish = input(true);
  finder = viewChild<ElementRef<HTMLDialogElement>>('finderDialog');
  library = signal<PickerDoc[]>([]);
  loading = signal(false);
  query = signal('');
  uploading = signal(false);
  err = signal('');
  uploadPublic = true;
  accept = acceptDocuments; icon = fileIcon; isImage = isImage;

  private byId = computed(() => {
    const m = new Map<number, PickerDoc>();
    for (const d of [...this.known(), ...this.library()]) m.set(d.id, { ...m.get(d.id), ...d });
    return m;
  });
  attached = computed(() => this.ids().map(id => this.byId().get(id) ?? { id, title: `Document ${id}` }));
  matches = computed(() => {
    const q = this.query().trim().toLowerCase();
    return this.library().filter(d => !this.ids().includes(d.id)
      && (!q || `${d.title ?? ''} ${d.fileName ?? ''}`.toLowerCase().includes(q))).slice(0, 100);
  });

  async openFinder() {
    this.finder()?.nativeElement.showModal();
    if (!this.library().length) {
      this.loading.set(true);
      try { this.library.set(await this.api.get('/api/documents')); } catch (e) { this.err.set(errorText(e)); }
      finally { this.loading.set(false); }
    }
  }

  attach(d: PickerDoc) {
    if (!this.ids().includes(d.id)) this.ids.set([...this.ids(), d.id]);
    // The first image becomes the focus image, unless one is already chosen.
    if (this.allowFocus() && this.focusId() == null && isImage(d.contentType)) this.focusId.set(d.id);
    this.library.update(l => l.some(x => x.id === d.id) ? l : [d, ...l]);
    this.finder()?.nativeElement.close();
  }

  /** Unlinks the document from this post/event. The document itself is kept. */
  detach(id: number) {
    this.ids.set(this.ids().filter(x => x !== id));
    if (this.focusId() === id) this.focusId.set(null);
  }

  async upload(input: HTMLInputElement) {
    const files = Array.from(input.files ?? []);
    input.value = '';
    if (!files.length) return;
    this.uploading.set(true); this.err.set('');
    try {
      for (const f of files) {
        const d = await this.api.upload('/api/documents', f, this.uploadPublic && this.canPublish() ? { title: f.name, isPublic: true, visibility: 1 } : { title: f.name });
        this.attach(d);
      }
    } catch (e) { this.err.set(errorText(e)); }
    finally { this.uploading.set(false); }
  }
}
