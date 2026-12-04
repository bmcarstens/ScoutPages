import { Component, inject, signal } from '@angular/core';
import { DatePipe, DecimalPipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Api, errorText } from '../core/api';
import { Auth } from '../core/auth';
import { docTypeLabels, flagLabels, visibilityLabels } from '../core/enums';
import { acceptDocuments, fileIcon } from '../core/files';
import { flip, hasFlag } from '../core/enums';

@Component({
  imports: [FormsModule, DatePipe, DecimalPipe],
  template: `
  <h1>Documents</h1>
  @if (err()) { <div class="error">{{ err() }}</div> }
  @if (auth.has(auth.roles.ContentWriter)) {
    <div class="card">
      <h2 style="margin-top:0">Upload</h2>
      <div class="row">
        <label>Title <input [(ngModel)]="title"></label>
        <label>Type <select [(ngModel)]="type"><option [ngValue]="1">General</option><option [ngValue]="2">Form</option><option [ngValue]="4">Flyer</option></select></label>
        <label>File <input type="file" [accept]="acceptDocs" (change)="file = $any($event.target).files[0]"></label>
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
    @if (seesAll()) { <button [class.active]="filter() === 1" (click)="load(1)">General</button> }
  </div>
  <div class="table-wrap"><table>
    <tr><th>Document</th><th>Type</th><th>Visible to</th><th>Added</th><th></th></tr>
    @for (d of docs(); track d.id) {
      <tr>
        <td><a href="" (click)="$event.preventDefault(); api.openDocument(d.id, d.contentType)">{{ icon(d.contentType) }} {{ d.title || d.fileName }}</a>
          <div class="muted small">{{ d.fileName }} · {{ d.fileSizeBytes / 1024 | number: '1.0-0' }} KB {{ d.replacesDocumentId ? '· updated version' : '' }}</div></td>
        <td>{{ flags(d.documentType, types) }}</td>
        <td>{{ d.visibility ? flags(d.visibility, visLabels) : 'Private / shared' }}</td>
        <td>{{ d.dateCreated | date: 'mediumDate' }}</td>
        <td>
          @if (canEdit(d)) {
            <label class="btn secondary small" style="margin:0">Replace<input type="file" [accept]="acceptDocs" hidden (change)="replace(d, $any($event.target).files[0])"></label>
            <button class="small secondary" (click)="remove(d)">Remove</button>
          }
          @if (d.replacesDocumentId) { <button class="small secondary" (click)="history(d)">Versions</button> }
        </td>
      </tr>
      @if (versions()[d.id]; as vs) {
        <tr><td colspan="5">@for (v of vs; track v.id) { <div class="small"><a href="" (click)="$event.preventDefault(); api.openDocument(v.id, v.contentType)">{{ v.fileName }}</a> · {{ v.dateCreated | date: 'short' }}</div> }</td></tr>
      }
    } @empty { <tr><td colspan="5" class="muted">No documents.</td></tr> }
  </table></div>
  <p class="muted small">Documents are never overwritten: replacing one stores a new version and updates every post and event that used it.</p>`,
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

  ngOnInit() { this.load(null); }
  async load(t: number | null) { this.filter.set(t); this.docs.set(await this.api.get('/api/documents', { type: t })); }
  async run(f: () => Promise<any>) { this.err.set(''); try { await f(); await this.load(this.filter()); } catch (e) { this.err.set(errorText(e)); } }
  upload() {
    this.run(async () => {
      await this.api.upload('/api/documents', this.file!, { title: this.title, documentType: this.type, visibility: this.visibility, isPublic: (this.visibility & 1) !== 0 });
      this.title = ''; this.file = undefined;
    });
  }
  replace(d: any, f?: File) { if (f) this.run(() => this.api.upload(`/api/documents/${d.id}/replace`, f)); }
  remove(d: any) { if (confirm(`Remove "${d.title || d.fileName}"?`)) this.run(() => this.api.delete(`/api/documents/${d.id}`)); }
  async history(d: any) { const h = await this.api.get(`/api/documents/${d.id}/history`); this.versions.update(v => ({ ...v, [d.id]: h })); }
}
