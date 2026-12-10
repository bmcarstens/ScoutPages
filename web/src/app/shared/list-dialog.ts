import { Component, ElementRef, inject, output, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, errorText } from '../core/api';

export interface ListItemRow { id?: number; name: string; description: string; cost: number | null; iconUrl?: string | null }

/** A CSV a user can fill in: the header row the upload expects and one example item. */
export const listCsvTemplate = 'name,description,cost,icon\n"Camp T-shirt","Cotton, unit logo on the front",15.00,\n';

/**
 * Creates or edits a managed list in a modal dialog: name, description and items (name, description, cost, icon),
 * typed in or loaded from a CSV. Event Managers only. Emits the list's id when saved.
 */
@Component({
  selector: 'app-list-dialog',
  imports: [FormsModule],
  template: `
  <dialog #dlg class="card" style="max-width:860px;width:96vw;padding:1rem">
    <div class="between"><h2 style="margin:0">{{ id() ? 'Edit list' : 'New list' }}</h2>
      <button type="button" class="small secondary" (click)="close()">Close</button></div>
    @if (err()) { <div class="error">{{ err() }}@for (x of errs(); track $index) { <div class="small">{{ x }}</div> }</div> }
    @if (msg()) { <div class="ok">{{ msg() }}</div> }
    @if (loading()) { <p class="muted">Loading…</p> } @else {
      <div class="row">
        <label style="flex:2">Name * <input [(ngModel)]="name" maxlength="200" placeholder="T-shirt sizes"></label>
        <label style="flex:3">Description <input [(ngModel)]="description" maxlength="1000"></label>
      </div>

      <h3 class="group-heading">Items ({{ items().length }})</h3>
      <div style="max-height:45vh;overflow:auto">
        <table>
          <tr><th style="width:48px">Icon</th><th>Name *</th><th>Description</th><th style="width:110px">Cost</th><th style="width:1%"></th></tr>
          @for (it of items(); track $index; let i = $index) {
            <tr>
              <td>
                @if (it.iconUrl) { <img class="patch lg" [src]="it.iconUrl" alt=""> }
                @if (it.id) {
                  <label class="small link-like" [title]="it.iconUrl ? 'Replace the icon' : 'Add an icon'">{{ it.iconUrl ? 'change' : 'add' }}
                    <input type="file" hidden accept="image/png,image/jpeg,image/gif,image/webp,image/svg+xml" (change)="setIcon(it, $any($event.target))"></label>
                } @else { <span class="muted small" title="Save the list first">—</span> }
              </td>
              <td><input [(ngModel)]="it.name" maxlength="200" [attr.aria-label]="'Item ' + (i + 1) + ' name'"></td>
              <td><input [(ngModel)]="it.description" maxlength="1000" [attr.aria-label]="'Item ' + (i + 1) + ' description'"></td>
              <td><input type="number" min="0" step="0.01" [(ngModel)]="it.cost" [attr.aria-label]="'Item ' + (i + 1) + ' cost'"></td>
              <td style="white-space:nowrap">
                <button type="button" class="small secondary" title="Move up" [disabled]="i === 0" (click)="move(i, -1)">↑</button>
                <button type="button" class="small secondary" title="Remove" (click)="removeItem(i)">×</button>
              </td>
            </tr>
          } @empty { <tr><td colspan="5" class="muted small">No items yet. Add them below or load a CSV.</td></tr> }
        </table>
      </div>
      <button type="button" class="small secondary" style="margin-top:.4rem" (click)="addItem()">+ Item</button>

      <h3 class="group-heading">Load from a CSV</h3>
      <p class="small muted">The first row names the columns: <code>name</code>, <code>description</code>, <code>cost</code> and <code>icon</code>.
        The icon can be a web address (<code>https://…/badge.png</code>, downloaded for you), the image as base64, or a
        <code>data:image/png;base64,…</code> value, or the file name of an emblem that comes with the site
        (<code>merit-badge_camping.png</code>); PNG, JPEG, GIF, WebP or SVG up to 256 KB. Only <code>name</code> is required.
        <a href="" (click)="$event.preventDefault(); downloadTemplate()">Download a template</a>.
        If any row has a problem, nothing is loaded and every problem is listed. Unsaved changes above are saved first.</p>
      <div class="row" style="align-items:center">
        <label class="check" style="flex:0 0 auto;margin:0"><input type="checkbox" [(ngModel)]="replace">Replace the current items</label>
        <label class="btn secondary small" style="flex:0 0 auto;margin:0">Choose CSV…<input type="file" hidden accept=".csv,text/csv" (change)="uploadCsv($any($event.target))"></label>
      </div>

      <div class="actions" style="margin-top:1rem">
        <button type="button" (click)="save()" [disabled]="busy() || !name.trim()">{{ busy() ? 'Saving…' : 'Save list' }}</button>
        <button type="button" class="secondary" (click)="close()">Cancel</button>
      </div>
    }
  </dialog>`,
})
export class ListDialog {
  private api = inject(Api);
  saved = output<number>();
  private dlg = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');
  id = signal<number | null>(null);
  items = signal<ListItemRow[]>([]);
  err = signal(''); errs = signal<string[]>([]); msg = signal('');
  busy = signal(false); loading = signal(false);
  name = ''; description = ''; replace = false;

  /** Opens an existing list, or a new empty one (null). */
  async open(listId: number | null, suggestedName = '') {
    this.id.set(listId); this.clearMessages(); this.replace = false;
    this.name = suggestedName; this.description = ''; this.items.set([]);
    this.dlg().nativeElement.showModal();
    if (listId) await this.reload();
  }

  close() { this.dlg().nativeElement.close(); }

  private clearMessages() { this.err.set(''); this.errs.set([]); this.msg.set(''); }

  private async reload() {
    this.loading.set(true);
    try {
      const l = await this.api.get(`/api/lists/${this.id()}`);
      this.name = l.name; this.description = l.description ?? '';
      this.items.set(l.items.map((i: any) => ({ id: i.id, name: i.name, description: i.description ?? '', cost: i.cost, iconUrl: i.iconUrl })));
    } catch (e) { this.err.set(errorText(e)); }
    finally { this.loading.set(false); }
  }

  addItem() { this.items.update(l => [...l, { name: '', description: '', cost: null }]); }
  removeItem(i: number) { this.items.update(l => l.filter((_, x) => x !== i)); }
  move(i: number, by: number) {
    this.items.update(l => { const c = [...l]; [c[i], c[i + by]] = [c[i + by], c[i]]; return c; });
  }

  private body() {
    return {
      name: this.name.trim(), description: this.description.trim() || null,
      items: this.items().filter(i => i.name.trim() || i.id).map(i => ({
        id: i.id ?? null, name: i.name.trim(), description: i.description?.trim() || null,
        cost: i.cost === null || (i.cost as any) === '' ? null : +i.cost,
      })),
    };
  }

  /** Saves the name and items; returns false (with the problems shown) if it couldn't. */
  private async persist(): Promise<boolean> {
    this.clearMessages();
    if (!this.name.trim()) { this.err.set('Give the list a name.'); return false; }
    this.busy.set(true);
    try {
      if (this.id()) await this.api.put(`/api/lists/${this.id()}`, this.body());
      else this.id.set((await this.api.post('/api/lists', this.body())).id);
      return true;
    } catch (e: any) {
      this.err.set(errorText(e)); this.errs.set(e?.error?.errors?.length > 1 ? e.error.errors : []);
      return false;
    } finally { this.busy.set(false); }
  }

  async save() {
    if (!(await this.persist())) return;
    this.saved.emit(this.id()!);
    this.close();
  }

  async uploadCsv(input: HTMLInputElement) {
    const f = input.files?.[0];
    input.value = '';
    if (!f || !(await this.persist())) return;
    this.busy.set(true);
    try {
      const r = await this.api.upload(`/api/lists/${this.id()}/csv`, f, { replace: this.replace });
      await this.reload();
      this.msg.set(`Loaded ${r.added} item${r.added === 1 ? '' : 's'}${r.icons ? ` (${r.icons} with icons)` : ''}.`);
      this.saved.emit(this.id()!);
    } catch (e: any) {
      this.err.set(errorText(e)); this.errs.set(e?.error?.errors ?? []);
    } finally { this.busy.set(false); }
  }

  async setIcon(it: ListItemRow, input: HTMLInputElement) {
    const f = input.files?.[0];
    input.value = '';
    if (!f || !it.id) return;
    this.clearMessages();
    try {
      const r = await this.api.upload(`/api/lists/${this.id()}/items/${it.id}/icon`, f, {}, 'PUT');
      it.iconUrl = r.iconUrl; this.items.update(l => [...l]);
    } catch (e) { this.err.set(errorText(e)); }
  }

  downloadTemplate() {
    const url = URL.createObjectURL(new Blob([listCsvTemplate], { type: 'text/csv' }));
    const a = document.createElement('a'); a.href = url; a.download = 'list-template.csv'; a.click();
    setTimeout(() => URL.revokeObjectURL(url), 10000);
  }
}
