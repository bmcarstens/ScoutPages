import { Component, inject, signal } from '@angular/core';
import { DatePipe, DecimalPipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Api, errorText } from '../core/api';
import { Auth } from '../core/auth';
import { docTypeLabels, flagLabels, visibilityLabels } from '../core/enums';
import { acceptDocuments, fileIcon, titleFromFileName } from '../core/files';
import { flip, hasFlag } from '../core/enums';
import { DocThumb } from '../shared/doc-thumb';

@Component({
  imports: [FormsModule, DatePipe, DecimalPipe, DocThumb],
  template: `
  <h1>Documents</h1>
  @if (err()) { <div class="error">{{ err() }}</div> }
  @if (auth.has(auth.roles.ContentWriter)) {
    <div class="card">
      <h2 style="margin-top:0">Upload</h2>
      <div class="row">
        <label>Title <input [(ngModel)]="title" placeholder="From the file name" maxlength="200"></label>
        <label>Type <select [(ngModel)]="type"><option [ngValue]="1">General</option><option [ngValue]="32">Image</option><option [ngValue]="2">Form</option><option [ngValue]="4">Flyer</option></select></label>
        <label>File <input type="file" [accept]="acceptDocs" (change)="pickFile($any($event.target).files[0])"></label>
        <p class="small muted">Word, Excel, PowerPoint, OpenDocument, PDF, RTF, text, CSV and images (JPEG, PNG, GIF, WebP, HEIC).</p>
      </div>
      <div><span class="muted small">Visible to:</span>
        @for (v of vis; track v.value) { <label class="check" style="display:inline-flex;margin-right:1rem"><input type="checkbox" [checked]="hasFlag(visibility, v.value)" (change)="visibility = flip(visibility, v.value)">{{ v.label }}</label> }
        <span class="muted small">(none = private to you)</span>
      </div>
      <button (click)="upload()" [disabled]="!file">Upload</button>
    </div>
  }
  <div class="tabs">
    <button [class.active]="filter() === null" (click)="load(null)">{{ seesAll() ? 'All' : 'Forms & flyers' }}</button>
    <button [class.active]="filter() === 2" (click)="load(2)">Forms</button>
    <button [class.active]="filter() === 4" (click)="load(4)">Flyers</button>
    @if (seesAll()) { <button [class.active]="filter() === 32" (click)="load(32)">Images</button>
      <button [class.active]="filter() === 1" (click)="load(1)">General</button> }
  </div>
  <div class="table-wrap"><table>
    <tr><th>Document</th><th>Type</th><th>Visible to</th><th>Added</th><th></th></tr>
    @for (d of docs(); track d.id) {
      <tr>
        <td><div class="doc-cell"><a href="" class="thumb-link" (click)="$event.preventDefault(); api.openDocument(d.id, d.contentType)" [title]="'Open ' + (d.title || d.fileName)">
            <app-doc-thumb [docId]="d.id" [contentType]="d.contentType" [size]="44" /></a>
          <div><a href="" (click)="$event.preventDefault(); api.openDocument(d.id, d.contentType)">{{ d.title || d.fileName }}</a>
          <div class="muted small">{{ d.fileName }} · {{ d.fileSizeBytes / 1024 | number: '1.0-0' }} KB {{ d.replacesDocumentId ? '· updated version' : '' }}</div></div></div></td>
        <td>{{ flags(d.documentType, types) }}</td>
        <td>{{ d.visibility ? flags(d.visibility, visLabels) : 'Private / shared' }}</td>
        <td>{{ d.dateCreated | date: 'mediumDate' }}</td>
        <td>
          @if (canEdit(d)) {
            <label class="btn secondary small" style="margin:0">Replace<input type="file" [accept]="acceptDocs" hidden (change)="replace(d, $any($event.target).files[0])"></label>
            <button class="small secondary" (click)="startEdit(d)">Edit</button>
            <button class="small secondary" (click)="remove(d)">Remove</button>
          }
          @if (d.replacesDocumentId) { <button class="small secondary" (click)="history(d)">Versions</button> }
        </td>
      </tr>
      @if (editing()?.id === d.id) {
        <tr><td colspan="5">
          <form class="edit-doc" (ngSubmit)="saveEdit()">
            <div class="row">
              <label style="flex:2 1 260px">Title <input name="t" [(ngModel)]="editing()!.title" maxlength="200" placeholder="From the file name"></label>
              @if (isWriter()) {
                <label style="flex:1 1 140px">Type <select name="ty" [(ngModel)]="editing()!.documentType">
                  <option [ngValue]="1">General</option><option [ngValue]="32">Image</option><option [ngValue]="2">Form</option><option [ngValue]="4">Flyer</option></select></label>
              }
            </div>
            @if (canPublish(editing()!)) {
              <div><span class="muted small">Visible to:</span>
                @for (v of vis; track v.value) { <label class="check" style="display:inline-flex;margin-right:1rem"><input type="checkbox" [checked]="hasFlag(editing()!.visibility, v.value)"
                  (change)="editing()!.visibility = flip(editing()!.visibility, v.value)">{{ v.label }}</label> }
                <span class="muted small">(none = private to you, and whoever sees what it's attached to)</span>
              </div>
            }
            <p class="small muted" style="margin:.3rem 0">File: {{ d.fileName }} · {{ d.extension || '?' }} · {{ d.contentType }}. To change the file itself, use Replace.</p>
            <div class="actions"><button type="submit" class="small" [disabled]="saving()">Save</button>
              <button type="button" class="small secondary" (click)="editing.set(null)">Cancel</button>
              <button type="button" class="small secondary" title="Make the title from the file's name" (click)="editing()!.title = fromName(d.fileName)">Title from file name</button></div>
          </form>
        </td></tr>
      }
      @if (versions()[d.id]; as vs) {
        <tr><td colspan="5">@for (v of vs; track v.id) { <div class="small doc-cell"><app-doc-thumb [docId]="v.id" [contentType]="v.contentType" [size]="24" /><a href="" (click)="$event.preventDefault(); api.openDocument(v.id, v.contentType)">{{ v.fileName }}</a> · {{ v.dateCreated | date: 'short' }}</div> }</td></tr>
      }
    } @empty { <tr><td colspan="5" class="muted">No documents.</td></tr> }
  </table></div>
  <p class="muted small">Documents are never overwritten: replacing one stores a new version and updates every post and event that used it.</p>`,
  styles: `
    .doc-cell { display: flex; align-items: center; gap: .6rem; }
    .thumb-link { display: inline-flex; }
    .edit-doc { background: var(--bg); border-radius: 8px; padding: .6rem .8rem; }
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
  /** The document being edited (its title, type and visibility). */
  editing = signal<{ id: number; title: string; documentType: number; visibility: number } | null>(null);
  saving = signal(false);
  /** Whether the title box still holds the title made from the last chosen file (so choosing another file replaces it). */
  private autoTitle = '';

  ngOnInit() { this.load(null); }
  async load(t: number | null) { this.filter.set(t); this.docs.set(await this.api.get('/api/documents', { type: t })); }
  async run(f: () => Promise<any>) { this.err.set(''); try { await f(); await this.load(this.filter()); } catch (e) { this.err.set(errorText(e)); } }
  pickFile(f?: File) {
    this.file = f;
    if (f && (!this.title.trim() || this.title === this.autoTitle)) this.title = this.autoTitle = titleFromFileName(f.name);
    // A picture is an Image (the server does the same for a General upload), and anything else isn't.
    if (f && this.type === 1 && f.type.startsWith('image/')) this.type = 32;
    else if (f && this.type === 32 && !f.type.startsWith('image/')) this.type = 1;
  }
  startEdit(d: any) {
    this.editing.set({ id: d.id, title: d.title || '', documentType: d.documentType & ~8 || 1, visibility: d.visibility | (d.isPublic ? 1 : 0) });
  }
  async saveEdit() {
    const e = this.editing();
    if (!e) return;
    this.saving.set(true);
    await this.run(async () => {
      await this.api.put(`/api/documents/${e.id}`, { title: e.title, documentType: e.documentType, visibility: e.visibility, isPublic: (e.visibility & 1) !== 0 });
      this.editing.set(null);
    });
    this.saving.set(false);
  }
  upload() {
    this.run(async () => {
      await this.api.upload('/api/documents', this.file!, { title: this.title, documentType: this.type, visibility: this.visibility, isPublic: (this.visibility & 1) !== 0 });
      this.title = this.autoTitle = ''; this.file = undefined;
    });
  }
  replace(d: any, f?: File) { if (f) this.run(() => this.api.upload(`/api/documents/${d.id}/replace`, f)); }
  remove(d: any) { if (confirm(`Remove "${d.title || d.fileName}"?`)) this.run(() => this.api.delete(`/api/documents/${d.id}`)); }
  async history(d: any) { const h = await this.api.get(`/api/documents/${d.id}/history`); this.versions.update(v => ({ ...v, [d.id]: h })); }
}
