import { Component, computed, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Api, errorText } from '../core/api';
import { Auth } from '../core/auth';
import { LookupService } from '../core/lookups';
import { conditionLabels, entries } from '../core/enums';
import { CheckinDialog } from '../shared/checkin-dialog';
import { CheckoutDialog } from '../shared/checkout-dialog';

@Component({
  imports: [FormsModule, DatePipe, RouterLink, CheckinDialog, CheckoutDialog],
  template: `
  <h1>Equipment</h1>
  @if (err()) { <div class="error">{{ err() }}</div> }
  @if (mine().length) {
    <div class="card"><h2 style="margin-top:0">Checked out to you</h2>
      @for (c of mine(); track c.id) { <div>{{ c.title }} {{ c.assetTag ? '(' + c.assetTag + ')' : '' }} since {{ c.checkoutDate | date: 'mediumDate' }} {{ c.eventTitle ? '· ' + c.eventTitle : '' }}
        <button class="small secondary" (click)="checkinDlg.open(c.id, c.title, c.condition)">Check in</button></div> }
    </div>
  }
  @if (isQm()) {
    <div class="card">
      <h2 style="margin-top:0">{{ edit.id ? 'Edit item' : 'Add item' }}</h2>
      <div class="row">
        <label>Title <input [(ngModel)]="edit.title"></label><label>Asset tag <input [(ngModel)]="edit.assetTag"></label>
        <label>Condition <select [(ngModel)]="edit.condition">@for (c of conds; track c.value) { <option [ngValue]="c.value">{{ c.label }}</option> }</select></label>
      </div>
      <div class="row">
        <label>Location <input [(ngModel)]="edit.location"></label>
        <label>Acquired <input type="date" [(ngModel)]="edit.dateAcquired"></label><label>Retired <input type="date" [(ngModel)]="edit.dateRetired"></label>
      </div>
      <button (click)="save()" [disabled]="!edit.title">Save</button> @if (edit.id) { <button class="secondary" (click)="reset()">Cancel</button> }
    </div>
  }
  <div class="tabs">
    <button [class.active]="view() === 'all'" (click)="view.set('all')">All equipment</button>
    <button [class.active]="view() === 'out'" (click)="view.set('out')">Checked out ({{ outCount() }})</button>
  </div>
  @if (view() === 'out') {
    <!-- Who has what: every item that's out, grouped by the member responsible for it. -->
    @for (g of byMember(); track g.userId) {
      <div class="card">
        <h2 style="margin-top:0"><a [routerLink]="['/people', g.userId]">{{ g.name }}</a> <span class="muted small">({{ g.items.length }})</span></h2>
        <div class="table-wrap"><table>
          <tr><th>Item</th><th>Tag</th><th>Since</th><th>Event</th><th></th></tr>
          @for (e of g.items; track e.id) {
            <tr>
              <td>{{ e.title }}</td><td>{{ e.assetTag }}</td><td>{{ e.checkout.checkoutDate | date: 'mediumDate' }}</td><td>{{ e.checkout.eventTitle }}</td>
              <td>@if (isQm() || g.userId === myId()) {
                <button class="small secondary" (click)="checkinDlg.open(e.checkout.id, e.title, e.condition)">Check in</button> }</td>
            </tr>
          }
        </table></div>
      </div>
    } @empty { <p class="muted">Nothing is checked out right now.</p> }
  } @else {
  <div class="row" style="align-items:center">
    <input type="search" placeholder="Search equipment by name, tag or location" [ngModel]="q()" (ngModelChange)="q.set($event)" style="flex:3 1 260px">
    <label class="check" style="flex:0 0 auto;margin:0"><input type="checkbox" [(ngModel)]="retired" (change)="load()">Show retired</label>
  </div>
  <div class="table-wrap"><table>
    <tr><th>Item</th><th>Tag</th><th>Condition</th><th>Location</th><th>Status</th><th></th></tr>
    @for (e of filtered(); track e.id) {
      <tr>
        <td><div class="title-row"><span>{{ e.title }}</span><span class="badges">@if (e.dateRetired) { <span class="badge">Retired</span> }</span></div></td><td>{{ e.assetTag }}</td><td>{{ cond[e.condition] }}</td><td>{{ e.location }}</td>
        <td>@if (e.checkout) { Out: {{ e.checkout.displayName }} <span class="muted small">{{ e.checkout.checkoutDate | date: 'shortDate' }} {{ e.checkout.eventTitle ?? '' }}</span> } @else { Available }</td>
        <td>
          @if (isQm()) {
            @if (!e.checkout && !e.dateRetired) {
              <button class="small" (click)="checkoutDlg.open(e.id, e.title, others())">Check out</button>
            }
            @if (e.checkout) {
              <button class="small secondary" (click)="checkinDlg.open(e.checkout.id, e.title, e.condition)">Check in</button>
            }
            <button class="small secondary" (click)="startEdit(e)">Edit</button>
          }
          <button class="small secondary" (click)="showHistory(e.id)">History</button>
        </td>
      </tr>
      @if (history()[e.id]; as h) {
        <tr><td colspan="6">@for (c of h; track c.id) { <div class="small">{{ c.displayName }}: out {{ c.checkoutDate | date: 'short' }} ({{ cond[c.checkoutCondition] }}) · in {{ (c.checkinDate | date: 'short') || '—' }} {{ c.checkinCondition ? '(' + cond[c.checkinCondition] + ')' : '' }} {{ c.eventTitle ?? '' }}
          @if (c.checkinNotes) { <div class="muted" style="margin-left:1rem;white-space:pre-wrap">“{{ c.checkinNotes }}”</div> }</div> } @empty { <span class="muted small">No history</span> }</td></tr>
      }
    } @empty { <tr><td colspan="6" class="muted">{{ q() ? 'No equipment matches “' + q() + '”.' : 'No equipment.' }}</td></tr> }
  </table></div>
  }
  <p class="muted small">Equipment assigned to an event can be checked out by attendees from the event page.</p>
  <app-checkin-dialog #checkinDlg (done)="load()" />
  <app-checkout-dialog #checkoutDlg (done)="load()" />`,
})
export class EquipmentPage {
  private api = inject(Api);
  private auth = inject(Auth);
  lookups = inject(LookupService);
  items = signal<any[]>([]); mine = signal<any[]>([]); history = signal<Record<number, any[]>>({});
  err = signal('');
  retired = false;
  /** Everyone but you, for the "Responsible person" choice. */
  others = () => this.lookups.directory().filter(u => u.id !== this.auth.me()?.id);
  q = signal('');
  view = signal<'all' | 'out'>('all');
  myId = () => this.auth.me()?.id;
  outCount = computed(() => this.items().filter(e => e.checkout).length);
  /** Items that are out, grouped by who has them (A–Z, you first). */
  byMember = computed(() => {
    const groups = new Map<number, { userId: number; name: string; items: any[] }>();
    for (const e of this.items().filter(x => x.checkout)) {
      const g = groups.get(e.checkout.userId) ?? { userId: e.checkout.userId, name: e.checkout.displayName, items: [] as any[] };
      g.items.push(e); groups.set(g.userId, g);
    }
    return [...groups.values()].sort((a, b) => (a.userId === this.myId() ? -1 : b.userId === this.myId() ? 1 : a.name.localeCompare(b.name)));
  });
  filtered = () => {
    const q = this.q().trim().toLowerCase();
    return q ? this.items().filter(e => `${e.title} ${e.assetTag ?? ''} ${e.location ?? ''}`.toLowerCase().includes(q)) : this.items();
  };
  edit: any = {};
  cond = conditionLabels; conds = entries(conditionLabels);
  isQm = () => this.auth.has(this.auth.roles.Quartermaster);
  ngOnInit() { this.reset(); this.load(); if (this.isQm()) this.lookups.loadDirectory(); }
  reset() { this.edit = { title: '', assetTag: '', condition: 2, location: '', dateAcquired: '', dateRetired: '' }; }
  async load() {
    const [items, mine] = await Promise.all([this.api.get('/api/equipment', { includeRetired: this.retired }), this.api.get('/api/equipment/mine')]);
    this.items.set(items); this.mine.set(mine);
  }
  async run(f: () => Promise<any>) { this.err.set(''); try { await f(); await this.load(); } catch (e) { this.err.set(errorText(e)); } }
  startEdit(e: any) { this.edit = { ...e }; window.scrollTo(0, 0); }
  save() {
    const b = { ...this.edit, dateAcquired: this.edit.dateAcquired || null, dateRetired: this.edit.dateRetired || null };
    this.run(async () => { this.edit.id ? await this.api.put(`/api/equipment/${this.edit.id}`, b) : await this.api.post('/api/equipment', b); this.reset(); });
  }
  async showHistory(id: number) { const h = await this.api.get(`/api/equipment/${id}/history`); this.history.update(x => ({ ...x, [id]: h })); }
}
