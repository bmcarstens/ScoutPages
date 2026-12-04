import { Component, inject, input, output, signal } from '@angular/core';
import { Api, errorText } from '../core/api';

/** User Manager: add, change or remove the icon/patch of a rank, award, position or den/patrol. */
@Component({
  selector: 'app-icon-edit',
  template: `
  <span class="icon-edit">
    @if (url()) { <img class="patch" [src]="url()" alt=""> }
    <label class="btn secondary small" style="margin:0" [title]="'PNG, JPEG, GIF, WebP or SVG, up to 256 KB'">{{ url() ? 'Change' : 'Add' }} icon
      <input type="file" hidden accept=".png,.jpg,.jpeg,.gif,.webp,.svg" (change)="upload($any($event.target))"></label>
    @if (url()) { <a href="" class="small" (click)="$event.preventDefault(); remove()">remove icon</a> }
    @if (err()) { <span class="small" style="color:var(--red)">{{ err() }}</span> }
  </span>`,
})
export class IconEdit {
  private api = inject(Api);
  /** ranks | awards | positions | units */
  kind = input.required<string>();
  itemId = input.required<number>();
  url = input<string | null | undefined>(null);
  changed = output<void>();
  err = signal('');

  async upload(el: HTMLInputElement) {
    const f = el.files?.[0];
    el.value = '';
    if (!f) return;
    this.err.set('');
    try { await this.api.upload(`/api/lookups/${this.kind()}/${this.itemId()}/icon`, f, {}, 'PUT'); this.changed.emit(); }
    catch (e) { this.err.set(errorText(e)); }
  }

  async remove() {
    this.err.set('');
    try { await this.api.delete(`/api/lookups/${this.kind()}/${this.itemId()}/icon`); this.changed.emit(); }
    catch (e) { this.err.set(errorText(e)); }
  }
}
