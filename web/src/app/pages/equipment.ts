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
        <label>Type <input [(ngModel)]="edit.type" list="equipment-types" maxlength="100" placeholder="Pick one or type a new type" autocomplete="off"></label>
        <datalist id="equipment-types">@for (t of types(); track t) { <option [value]="t"></option> }</datalist>
        <label>Condition <select [(ngModel)]="edit.condition">@for (c of conds; track c.value) { <option [ngValue]="c.value">{{ c.label }}</option> }</select></label>
      </div>
      <label class="check"><input type="checkbox" [(ngModel)]="edit.memberCheckout">Members can check it out (like tents): it can be offered on events and members check it out themselves.
        Untick for unit equipment that only a Quartermaster checks out.</label>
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
    <input type="search" placeholder="Search equipment by name, type, tag or location" [ngModel]="q()" (ngModelChange)="q.set($event)" style="flex:3 1 260px">
    @if (types().length) {
      <select [ngModel]="typeFilter()" (ngModelChange)="typeFilter.set($event)" aria-label="Type" style="flex:1 1 140px">
        <option value="">All types</option>@for (t of types(); track t) { <option [value]="t">{{ t }}</option> }
      </select>
    }
    <label class="check" style="flex:0 0 auto;margin:0"><input type="checkbox" [(ngModel)]="retired" (change)="load()">Show retired</label>
  </div>
  <!-- Grouped by type (A–Z, items without a type last), each with how many are available. -->
  @for (g of grouped(); track g.type) {
    <h2 class="group-heading">{{ g.type || 'No type' }} <span class="muted small">({{ g.available }} of {{ g.items.length }} available)</span></h2>
    <div class="table-wrap"><table class="equipment-table">
      <tr><th>Item</th><th>Tag</th><th>Condition</th><th>Location</th><th>Status</th><th></th></tr>
      @for (e of g.items; track e.id) {
        <tr>
          <td><div class="title-row"><span>{{ e.title }}</span><span class="badges">@if (!e.memberCheckout) { <span class="badge" title="Only a Quartermaster checks it out; not offered on events">Unit equipment</span> }@if (e.dateRetired) { <span class="badge">Retired</span> }</span></div></td>
          <td>{{ e.assetTag }}</td><td>{{ cond[e.condition] }}</td><td>{{ e.location }}</td>
          <td>@if (e.checkout) { Out: {{ e.checkout.displayName }} <span class="muted small">{{ e.checkout.checkoutDate | date: 'shortDate' }} {{ e.checkout.eventTitle ?? '' }}</span> } @else if (e.dateRetired) { Retired } @else { Available }</td>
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
      }
    </table></div>
  } @empty { <p class="muted">{{ q() ? 'No equipment matches “' + q() + '”.' : 'No equipment.' }}</p> }
  }
  <p class="muted small">Equipment members can check out, once assigned to an event, can be checked out by attendees from the event page.
    Unit equipment is checked out by a Quartermaster.</p>
  <app-checkin-dialog #checkinDlg (done)="load()" />
  <app-checkout-dialog #checkoutDlg (done)="load()" />`,
  /* The same columns line up from one type's table to the next. */
  styles: `.equipment-table { table-layout: fixed; width: 100%; }
    .equipment-table th:nth-child(1) { width: 28%; } .equipment-table th:nth-child(2) { width: 9%; } .equipment-table th:nth-child(3) { width: 9%; }
    .equipment-table th:nth-child(4) { width: 14%; } .equipment-table th:nth-child(5) { width: 18%; }
    @media (max-width: 700px) { .equipment-table { table-layout: auto; } }`,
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
  typeFilter = signal('');
  /** Types already in use, for the type suggestions and filter. */
  types = signal<string[]>([]);
  filtered = () => {
    const q = this.q().trim().toLowerCase(), t = this.typeFilter();
    return this.items().filter(e => (!t || e.type === t)
      && (!q || `${e.title} ${e.type ?? ''} ${e.assetTag ?? ''} ${e.location ?? ''}`.toLowerCase().includes(q)));
  };
  /** The equipment shown (search and type filter applied), one group per type: A–Z, items without a type last. */
  grouped = () => {
    const groups = new Map<string, any[]>();
    for (const e of this.filtered()) {
      const t = e.type?.trim() || '';
      groups.set(t, [...(groups.get(t) ?? []), e]);
    }
    return [...groups.entries()]
      .sort(([a], [b]) => (!a ? 1 : !b ? -1 : a.localeCompare(b)))
      .map(([type, items]) => ({ type, items, available: items.filter(e => !e.checkout && !e.dateRetired).length }));
  };
  edit: any = {};
  cond = conditionLabels; conds = entries(conditionLabels);
  isQm = () => this.auth.has(this.auth.roles.Quartermaster);
  ngOnInit() { this.reset(); this.load(); if (this.isQm()) this.lookups.loadDirectory(); }
  reset() { this.edit = { title: '', assetTag: '', type: '', memberCheckout: true, condition: 2, location: '', dateAcquired: '', dateRetired: '' }; }
  async load() {
    const [items, mine, types] = await Promise.all([this.api.get('/api/equipment', { includeRetired: this.retired }), this.api.get('/api/equipment/mine'),
      this.api.get<string[]>('/api/equipment/types')]);
    this.items.set(items); this.mine.set(mine); this.types.set(types);
    if (this.typeFilter() && !types.includes(this.typeFilter())) this.typeFilter.set('');
  }
  async run(f: () => Promise<any>) { this.err.set(''); try { await f(); await this.load(); } catch (e) { this.err.set(errorText(e)); } }
  startEdit(e: any) { this.edit = { ...e }; window.scrollTo(0, 0); }
  save() {
    const b = { ...this.edit, type: this.edit.type?.trim() || null, dateAcquired: this.edit.dateAcquired || null, dateRetired: this.edit.dateRetired || null };
    this.run(async () => { this.edit.id ? await this.api.put(`/api/equipment/${this.edit.id}`, b) : await this.api.post('/api/equipment', b); this.reset(); });
  }
  async showHistory(id: number) { const h = await this.api.get(`/api/equipment/${id}/history`); this.history.update(x => ({ ...x, [id]: h })); }
}
