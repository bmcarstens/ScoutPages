import { Component, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, errorText } from '../core/api';
import { LookupService } from '../core/lookups';
import { userTypeLabels } from '../core/enums';

/**
 * Who else may edit a post or event (Content Writers on posts, Event Managers on events). An editor changes its
 * content only: they don't see answers, RSVPs, rosters or attendance, and can't publish, delete or add editors.
 */
@Component({
  selector: 'app-editors-panel',
  imports: [FormsModule],
  template: `
  <div class="card">
    <h2 style="margin-top:0">Editors</h2>
    <p class="small muted">Let other members edit this {{ kind() }}. They can change {{ what() }}, but can't publish or delete it, and don't see
      {{ kind() === 'post' ? 'its answers or who has read it' : 'its roster, RSVPs or attendance' }}.</p>
    @if (err()) { <div class="error">{{ err() }}</div> }
    @for (e of editors(); track e.userId) {
      <div class="between admin-row"><span>{{ e.displayName }} <span class="muted small">{{ types[e.userType] }}</span></span>
        <button type="button" class="small secondary" (click)="remove(e)">Remove</button></div>
    } @empty { <p class="small muted">No editors yet.</p> }
    <div class="row" style="margin-top:.5rem;align-items:end">
      <label>Add an editor
        <select [(ngModel)]="addId" [ngModelOptions]="{ standalone: true }"><option [ngValue]="null">Choose a member…</option>
          @for (u of candidates(); track u.id) { <option [ngValue]="u.id">{{ u.displayName }} ({{ types[u.userType] }})</option> }
        </select></label>
      <button type="button" style="flex:0 0 auto" [disabled]="!addId" (click)="add()">Add</button>
    </div>
  </div>`,
})
export class EditorsPanel {
  private api = inject(Api);
  private lookups = inject(LookupService);
  /** "post" or "event". */
  kind = input.required<'post' | 'event'>();
  /** The post's or event's id. */
  itemId = input.required<string | number>();
  editors = signal<{ userId: number; displayName: string; userType: number }[]>([]);
  err = signal('');
  addId: number | null = null;
  types = userTypeLabels;
  what = computed(() => this.kind() === 'post' ? 'its text, audience, questions and attachments' : 'its details, costs, questions and attachments');
  candidates = computed(() => this.lookups.directory().filter(u => !this.editors().some(e => e.userId === u.id)));
  private base = () => `/api/${this.kind()}s/${this.itemId()}/editors`;

  async ngOnInit() {
    this.lookups.loadDirectory();
    await this.load();
  }

  async load() {
    try { this.editors.set(await this.api.get(this.base())); } catch (e) { this.err.set(errorText(e)); }
  }

  async add() {
    this.err.set('');
    try { await this.api.post(`${this.base()}/${this.addId}`); this.addId = null; await this.load(); }
    catch (e) { this.err.set(errorText(e)); }
  }

  async remove(e: { userId: number; displayName: string }) {
    if (!confirm(`Stop ${e.displayName} editing this ${this.kind()}?`)) return;
    this.err.set('');
    try { await this.api.delete(`${this.base()}/${e.userId}`); await this.load(); }
    catch (x) { this.err.set(errorText(x)); }
  }
}
