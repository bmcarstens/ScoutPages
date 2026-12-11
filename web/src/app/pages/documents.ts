import { Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { DatePipe, DecimalPipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Api, errorText } from '../core/api';
import { Auth } from '../core/auth';
import { docTypeLabels, flagLabels, visibilityLabels } from '../core/enums';
import { acceptDocuments, fileIcon, titleFromFileName } from '../core/files';
import { flip, hasFlag } from '../core/enums';
import { DocPreviews, DocThumb } from '../shared/doc-thumb';

@Component({
  imports: [FormsModule, DatePipe, DecimalPipe, DocThumb],
  template: `
  @if (err()) { <div class="error">{{ err() }}</div> }
  <div class="tabs-bar">
    <div class="tabs">
      <button [class.active]="filter() === 4" (click)="load(4)">Flyers</button>
      <button [class.active]="filter() === 2" (click)="load(2)">Forms</button>
      @if (seesAll()) { <button [class.active]="filter() === 32" (click)="load(32)">Images</button>
        <button [class.active]="filter() === 1" (click)="load(1)">General</button>
        <button [class.active]="filter() === null" (click)="load(null)">All</button> }
    </div>
    @if (auth.has(auth.roles.ContentWriter) && !uploadOpen()) { <button type="button" (click)="openUpload()">⬆ Upload document</button> }
  </div>
  @if (uploadOpen()) {
    <div class="card">
      <div class="between"><h2 style="margin:0">Upload a document</h2>
        <button type="button" class="small secondary" (click)="uploadOpen.set(false)">Close</button></div>
      <div class="row">
        <label>Title <input [(ngModel)]="title" placeholder="From the file name" maxlength="200"></label>
        <label>Type <select [(ngModel)]="type"><option [ngValue]="1">General</option><option [ngValue]="32">Image</option><option [ngValue]="2">Form</option><option [ngValue]="4">Flyer</option></select></label>
        <label>File <input #fileInput type="file" [accept]="acceptDocs" (change)="pickFile($any($event.target).files[0])"></label>
        <p class="small muted">Word, Excel, PowerPoint, OpenDocument, PDF, RTF, text, CSV and images (JPEG, PNG, GIF, WebP, HEIC).</p>
      </div>
      <div><span class="muted small">Visible to:</span>
        @for (v of vis; track v.value) { <label class="check" style="display:inline-flex;margin-right:1rem"><input type="checkbox" [checked]="hasFlag(visibility, v.value)" (change)="visibility = flip(visibility, v.value)">{{ v.label }}</label> }
        <span class="muted small">(none = private to you)</span>
      </div>
      <button (click)="upload()" [disabled]="!file">Upload</button>
    </div>
  }
  @if (tiles()) {
    <!-- Forms, flyers, images and general documents: just their previews. Click one to open it; hover for download (and edit). -->
    <div class="tile-grid">
      @for (d of shown(); track d.id) {
        <div class="tile" [class.removed]="d.isRemoved" [title]="(d.title || d.fileName) + (d.isRemoved ? ' (removed)' : '')">
          <button type="button" class="tile-open" (click)="api.openDocument(d.id, d.contentType)" [attr.aria-label]="'Open ' + (d.title || d.fileName)">
            <app-doc-thumb [docId]="d.id" [contentType]="d.contentType" [fill]="true" />
            @if (!canPreview(d.contentType)) { <span class="tile-name">{{ d.title || d.fileName }}</span> }
          </button>
          @if (d.isRemoved) { <span class="removed-badge">Removed</span> }
          <div class="tile-actions">
            <button type="button" class="tile-btn" title="Download" [attr.aria-label]="'Download ' + (d.title || d.fileName)" (click)="download(d)">⬇</button>
            @if (d.isRemoved) {
              @if (canEdit(d)) { <button type="button" class="tile-btn" title="Restore" [attr.aria-label]="'Restore ' + (d.title || d.fileName)" (click)="restore(d)">↺</button> }
            } @else if (canEdit(d)) { <button type="button" class="tile-btn" title="Edit" [attr.aria-label]="'Edit ' + (d.title || d.fileName)" (click)="startEdit(d)">✎</button> }
          </div>
        </div>
      } @empty { <p class="muted">No documents.</p> }
    </div>
  } @else {
  <div class="table-wrap"><table>
    <tr><th>Document</th><th>Type</th><th>Visible to</th><th>Added</th><th></th></tr>
    @for (d of shown(); track d.id) {
      <tr [class.removed]="d.isRemoved">
        <td><div class="doc-cell"><a href="" class="thumb-link" (click)="$event.preventDefault(); api.openDocument(d.id, d.contentType)" [title]="'Open ' + (d.title || d.fileName)">
            <app-doc-thumb [docId]="d.id" [contentType]="d.contentType" [size]="44" /></a>
          <div><a href="" (click)="$event.preventDefault(); api.openDocument(d.id, d.contentType)">{{ d.title || d.fileName }}</a>
          <div class="muted small">{{ d.fileName }} · {{ d.fileSizeBytes / 1024 | number: '1.0-0' }} KB {{ d.replacesDocumentId ? '· updated version' : '' }}</div></div></div></td>
        <td>{{ flags(d.documentType, types) }}</td>
        <td>{{ d.visibility ? flags(d.visibility, visLabels) : 'Private / shared' }}</td>
        <td>{{ d.dateCreated | date: 'mediumDate' }}</td>
        <td>
          @if (d.isRemoved) {
            <span class="badge">Removed</span>
            @if (canEdit(d)) { <button class="small secondary" (click)="restore(d)">Restore</button> }
          } @else if (canEdit(d)) {
            <label class="btn secondary small" style="margin:0">Replace<input type="file" [accept]="acceptDocs" hidden (change)="replace(d, $any($event.target).files[0])"></label>
            <button class="small secondary" (click)="startEdit(d)">Edit</button>
            <button class="small secondary" (click)="remove(d)">Remove</button>
          }
          @if (d.replacesDocumentId) { <button class="small secondary" (click)="history(d)">Versions</button> }
        </td>
      </tr>
      @if (versions()[d.id]; as vs) {
        <tr><td colspan="5">@for (v of vs; track v.id) { <div class="small doc-cell"><app-doc-thumb [docId]="v.id" [contentType]="v.contentType" [size]="24" /><a href="" (click)="$event.preventDefault(); api.openDocument(v.id, v.contentType)">{{ v.fileName }}</a> · {{ v.dateCreated | date: 'short' }}</div> }</td></tr>
      }
    } @empty { <tr><td colspan="5" class="muted">No documents.</td></tr> }
  </table></div>
  }
  <dialog #editDlg class="card edit-dlg" (close)="editing.set(null)">
    @if (editing(); as e) {
      <form (ngSubmit)="saveEdit()">
        <div class="between"><h2 style="margin:0">Edit document</h2><button type="button" class="small secondary" (click)="closeEdit()">Close</button></div>
        @if (editErr()) { <div class="error">{{ editErr() }}</div> }
        <div class="row" style="margin-top:.6rem">
          <label style="flex:2 1 260px">Title <input name="t" [(ngModel)]="e.title" maxlength="200" placeholder="From the file name"></label>
          @if (isWriter()) {
            <label style="flex:1 1 140px">Type <select name="ty" [(ngModel)]="e.documentType">
              <option [ngValue]="1">General</option><option [ngValue]="32">Image</option><option [ngValue]="2">Form</option><option [ngValue]="4">Flyer</option></select></label>
          }
        </div>
        @if (canPublish(e)) {
          <div><span class="muted small">Visible to:</span>
            @for (v of vis; track v.value) { <label class="check" style="display:inline-flex;margin-right:1rem"><input type="checkbox" [checked]="hasFlag(e.visibility, v.value)"
              (change)="e.visibility = flip(e.visibility, v.value)">{{ v.label }}</label> }
            <span class="muted small">(none = private to you, and whoever sees what it's attached to)</span>
          </div>
        }
        <p class="small muted" style="margin:.4rem 0">File: {{ e.doc.fileName }} · {{ e.doc.extension || '?' }} · {{ e.doc.contentType }} ·
          {{ e.doc.fileSizeBytes / 1024 | number: '1.0-0' }} KB · added {{ e.doc.dateCreated | date: 'mediumDate' }}</p>
        <div class="actions">
          <button type="submit" class="small" [disabled]="saving()">Save</button>
          <button type="button" class="small secondary" (click)="closeEdit()">Cancel</button>
          <button type="button" class="small secondary" title="Make the title from the file's name" (click)="e.title = fromName(e.doc.fileName)">Title from file name</button>
          <span class="spacer" style="flex:1"></span>
          <label class="btn secondary small" style="margin:0" title="Upload a new version (every post and event using it gets the new one)">Replace file…
            <input type="file" [accept]="acceptDocs" hidden (change)="replace(e.doc, $any($event.target).files[0]); closeEdit()"></label>
          <button type="button" class="small danger" (click)="remove(e.doc); closeEdit()">Remove</button>
        </div>
      </form>
    }
  </dialog>
  <p class="muted small">Documents are never overwritten: replacing one stores a new version and updates every post and event that used it.</p>`,
  styles: `
    .doc-cell { display: flex; align-items: center; gap: .6rem; }
    .tabs-bar { display: flex; align-items: flex-start; gap: .75rem; flex-wrap: wrap-reverse; }
    .tabs-bar .tabs { flex: 1 1 auto; }
    .tabs-bar > button { flex: 0 0 auto; margin-left: auto; }
    .thumb-link { display: inline-flex; }
    .tile-grid { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: .8rem; margin: .6rem 0 1rem; }
    @media (max-width: 900px) { .tile-grid { grid-template-columns: repeat(3, minmax(0, 1fr)); } }
    @media (max-width: 560px) { .tile-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); gap: .5rem; } }
    .tile { position: relative; aspect-ratio: 3 / 4; border: 1px solid var(--line); border-radius: var(--radius); overflow: hidden; background: var(--card); }
    .tile-open { all: unset; box-sizing: border-box; cursor: zoom-in; width: 100%; height: 100%; display: flex; flex-direction: column;
      align-items: center; justify-content: center; gap: .4rem; }
    .tile-open:focus-visible { outline: 3px solid var(--button-bg); outline-offset: -3px; }
    .tile-open app-doc-thumb { flex: 1 1 auto; min-height: 0; }
    .tile-name { padding: 0 .6rem .6rem; font-size: .85rem; text-align: center; overflow: hidden; display: -webkit-box; -webkit-line-clamp: 2; -webkit-box-orient: vertical; }
    .tile-actions { position: absolute; top: .4rem; right: .4rem; display: flex; gap: .3rem; opacity: 0; transition: opacity .15s; }
    .tile:hover .tile-actions, .tile:focus-within .tile-actions { opacity: 1; }
    @media (hover: none) { .tile-actions { opacity: 1; } }
    .tile-btn { width: 2.1rem; height: 2.1rem; padding: 0; justify-content: center; border-radius: 50%; font-size: 1rem; line-height: 1;
      background: rgba(0,0,0,.6); color: #fff; border: 0; }
    .tile-btn:hover { background: rgba(0,0,0,.8); }
    .edit-dlg { max-width: 640px; width: 95vw; padding: 1rem; }
    /* Removed documents (their editors see them, last, to restore them). */
    .tile.removed .tile-open, tr.removed td:not(:last-child) { opacity: .45; filter: grayscale(1); }
    .removed-badge { position: absolute; left: .4rem; top: .4rem; font-size: .75rem; padding: .1rem .45rem; border-radius: 999px;
      background: rgba(0,0,0,.6); color: #fff; }
  `,
})
export class DocumentsPage {
  acceptDocs = acceptDocuments; icon = fileIcon;
  hasFlag = hasFlag; flip = flip;
  api = inject(Api);
  auth = inject(Auth);
  docs = signal<any[]>([]);
  versions = signal<Record<number, any[]>>({});
  filter = signal<number | null>(null);
  err = signal('');
  title = ''; type = 1; visibility = 0; file?: File;
  vis = Object.entries(visibilityLabels).map(([k, v]) => ({ value: +k, label: v }));
  types = docTypeLabels; visLabels = visibilityLabels;
  flags = (v: number, m: Record<number, string>) => flagLabels(v, m);
  /** Content Writers and Event Managers see every document type; other members see forms and flyers. */
  seesAll = () => this.auth.has(this.auth.roles.ContentWriter) || this.auth.has(this.auth.roles.EventManager);
  canEdit = (d: any) => this.auth.has(this.auth.roles.ContentWriter) || d.uploadedByUserId === this.auth.me()?.id;
  isWriter = () => this.auth.has(this.auth.roles.ContentWriter);
  /** Who can see it: Content Writers for any document, Event Managers for plain (General or Image) ones they uploaded. */
  canPublish = (e: { documentType: number }) => this.isWriter() || (this.auth.has(this.auth.roles.EventManager) && (e.documentType === 1 || e.documentType === 32));
  fromName = titleFromFileName;
  /** The document being edited (its title, type and visibility), in the edit dialog. */
  editing = signal<{ doc: any; title: string; documentType: number; visibility: number } | null>(null);
  editErr = signal('');
  /** The upload form shows after "Upload document" is chosen. */
  uploadOpen = signal(false);
  editDlg = viewChild.required<ElementRef<HTMLDialogElement>>('editDlg');
  fileInput = viewChild<ElementRef<HTMLInputElement>>('fileInput');
  /** The type tabs show tiles (previews only); "All" stays a list with the details. */
  tiles = () => this.filter() !== null;
  /** Tiles by name (the list stays newest first); removed documents last. */
  shown = computed(() => {
    const name = (d: any) => (d.title || d.fileName || '') as string;
    const list = [...this.docs()];
    if (this.tiles()) list.sort((a, b) => name(a).localeCompare(name(b), undefined, { numeric: true, sensitivity: 'base' }));
    return list.sort((a, b) => (a.isRemoved ? 1 : 0) - (b.isRemoved ? 1 : 0));
  });
  canPreview = DocPreviews.canPreview;
  saving = signal(false);
  /** Whether the title box still holds the title made from the last chosen file (so choosing another file replaces it). */
  private autoTitle = '';

  /** Flyers first. */
  ngOnInit() { this.load(4); }
  async load(t: number | null) {
    this.filter.set(t);
    // A new upload is of the tab's type (All keeps the last one chosen); not while a file is already chosen for it.
    if (t !== null && !this.file) this.type = t;
    this.docs.set(await this.api.get('/api/documents', { type: t }));
  }
  openUpload() {
    const t = this.filter();
    if (t !== null && !this.file) this.type = t;
    this.uploadOpen.set(true);
  }
  async run(f: () => Promise<any>) { this.err.set(''); try { await f(); await this.load(this.filter()); } catch (e) { this.err.set(errorText(e)); } }
  pickFile(f?: File) {
    this.file = f;
    if (f && (!this.title.trim() || this.title === this.autoTitle)) this.title = this.autoTitle = titleFromFileName(f.name);
    // A picture is an Image (the server does the same for a General upload), and anything else isn't.
    if (f && this.type === 1 && f.type.startsWith('image/')) this.type = 32;
    else if (f && this.type === 32 && !f.type.startsWith('image/')) this.type = 1;
  }
  startEdit(d: any) {
    this.editErr.set('');
    this.editing.set({ doc: d, title: d.title || '', documentType: d.documentType & ~8 || 1, visibility: d.visibility | (d.isPublic ? 1 : 0) });
    this.editDlg().nativeElement.showModal();
  }
  closeEdit() { this.editDlg().nativeElement.close(); }
  async saveEdit() {
    const e = this.editing();
    if (!e) return;
    this.saving.set(true); this.editErr.set('');
    try {
      await this.api.put(`/api/documents/${e.doc.id}`, { title: e.title, documentType: e.documentType, visibility: e.visibility, isPublic: (e.visibility & 1) !== 0 });
      this.closeEdit();
      await this.load(this.filter());
    } catch (x) { this.editErr.set(errorText(x)); }
    finally { this.saving.set(false); }
  }
  restore(d: any) { this.run(() => this.api.post(`/api/documents/${d.id}/restore`)); }
  download(d: any) { this.api.download(`/api/documents/${d.id}`).catch(e => this.err.set(errorText(e))); }
  upload() {
    this.run(async () => {
      await this.api.upload('/api/documents', this.file!, { title: this.title, documentType: this.type, visibility: this.visibility, isPublic: (this.visibility & 1) !== 0 });
      // Ready for the next file: the file and its title are cleared; the type and who can see it stay.
      this.title = this.autoTitle = ''; this.file = undefined;
      const input = this.fileInput()?.nativeElement;
      if (input) input.value = '';
    });
  }
  replace(d: any, f?: File) { if (f) this.run(() => this.api.upload(`/api/documents/${d.id}/replace`, f)); }
  /** Only marks it removed: members stop seeing it; its editors still see it, grayed out, and can restore it. */
  remove(d: any) {
    if (confirm(`Remove "${d.title || d.fileName}"? Members won't see it any more. It stays here, grayed out, and can be restored.`))
      this.run(() => this.api.delete(`/api/documents/${d.id}`));
  }
  async history(d: any) { const h = await this.api.get(`/api/documents/${d.id}/history`); this.versions.update(v => ({ ...v, [d.id]: h })); }
}
