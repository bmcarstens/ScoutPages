import { Component, inject, signal } from '@angular/core';
import { DatePipe, DecimalPipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Api, errorText } from '../core/api';
import { SystemTabs } from '../shared/system-tabs';

interface LogRow {
  id: number; at: string; unitId: number; unit?: string; userId?: number; user?: string; action: string;
  entityType?: string; entityId?: number; detail?: string; ipAddress?: string;
}

/**
 * System > Logs: the audit log. A System Manager sees their unit's; the System Admin unit's System Managers see every
 * unit's (and can pick one). Filter by text, action and dates, and download what matches as CSV.
 */
@Component({
  imports: [FormsModule, DatePipe, DecimalPipe, SystemTabs],
  template: `
  <h1>System</h1>
  <app-system-tabs active="logs" />
  @if (err()) { <div class="error">{{ err() }}</div> }
  <div class="card">
    <p class="small muted" style="margin-top:0">Everything recorded in {{ allUnits() ? 'every unit' : 'this unit' }}: sign-ins, changes, health form views,
      emails and more. Entries can't be changed or removed.</p>
    <div class="row" style="align-items:end;flex-wrap:wrap">
      @if (allUnits()) {
        <label>Unit <select [(ngModel)]="f.unitId" (ngModelChange)="search()">
          <option [ngValue]="null">All units</option>
          @for (u of units(); track u.id) { <option [ngValue]="u.id">{{ u.name }}</option> }
        </select></label>
      }
      <label>Action <select [(ngModel)]="f.action" (ngModelChange)="search()">
        <option [ngValue]="''">Any action</option>
        @for (a of actions(); track a) { <option [ngValue]="a">{{ a }}</option> }
      </select></label>
      <label>From <input type="date" [(ngModel)]="f.from" (ngModelChange)="search()"></label>
      <label>To <input type="date" [(ngModel)]="f.to" (ngModelChange)="search()"></label>
      <label style="flex:2 1 200px">Search <input type="search" [(ngModel)]="f.q" (keyup.enter)="search()" (search)="search()" placeholder="Detail, item or IP address"></label>
      <span class="actions" style="flex:0 0 auto">
        <button class="secondary" (click)="search()" [disabled]="busy()">Search</button>
        <button (click)="download()" [disabled]="busy() || !total()">Download CSV</button>
      </span>
    </div>
  </div>

  <p class="small muted">{{ total() | number }} entr{{ total() === 1 ? 'y' : 'ies' }}@if (total() > rows().length) {, showing {{ skip() + 1 }}–{{ skip() + rows().length }}}.</p>
  <div class="table-wrap"><table>
    <tr><th>When</th>@if (allUnits()) { <th>Unit</th> }<th>Member</th><th>Action</th><th>Item</th><th>Detail</th><th>IP address</th></tr>
    @for (r of rows(); track r.id) {
      <tr>
        <td style="white-space:nowrap">{{ r.at | date: 'MMM d, y, h:mm:ss a' }}</td>
        @if (allUnits()) { <td>{{ r.unit ?? r.unitId }}</td> }
        <td>{{ r.user ?? (r.userId ? '#' + r.userId : '—') }}</td>
        <td><code>{{ r.action }}</code></td>
        <td class="small">{{ r.entityType }}{{ r.entityId ? ' #' + r.entityId : '' }}</td>
        <td class="small" style="word-break:break-word">{{ r.detail }}</td>
        <td class="small">{{ r.ipAddress }}</td>
      </tr>
    } @empty { <tr><td [attr.colspan]="allUnits() ? 7 : 6" class="muted">{{ busy() ? 'Loading…' : 'No entries match.' }}</td></tr> }
  </table></div>
  @if (total() > take) {
    <div class="actions" style="margin-top:.6rem">
      <button class="small secondary" (click)="page(-1)" [disabled]="busy() || skip() === 0">Newer</button>
      <button class="small secondary" (click)="page(1)" [disabled]="busy() || skip() + take >= total()">Older</button>
    </div>
  }`,
})
export class AuditLogPage {
  private api = inject(Api);
  err = signal(''); busy = signal(false);
  rows = signal<LogRow[]>([]);
  total = signal(0); skip = signal(0);
  allUnits = signal(false);
  actions = signal<string[]>([]);
  units = signal<{ id: number; name: string }[]>([]);
  readonly take = 100;
  f = { q: '', action: '', from: '', to: '', unitId: null as number | null };

  async ngOnInit() {
    try {
      const r = await this.api.get<any>('/api/audit/filters');
      this.allUnits.set(r.allUnits); this.actions.set(r.actions); this.units.set(r.units ?? []);
    } catch (e) { this.err.set(errorText(e)); return; }
    this.search();
  }

  /** The filters as query parameters. Dates are the member's own days (from the start of From to the end of To). */
  private params() {
    const day = (d: string, next = false) => { if (!d) return null; const x = new Date(d + 'T00:00:00'); if (next) x.setDate(x.getDate() + 1); return x.toISOString(); };
    return { q: this.f.q.trim() || null, action: this.f.action || null, from: day(this.f.from), to: day(this.f.to, true), unitId: this.f.unitId };
  }

  search() { this.skip.set(0); this.load(); }
  page(dir: number) { this.skip.set(Math.max(0, this.skip() + dir * this.take)); this.load(); }

  async load() {
    this.busy.set(true); this.err.set('');
    try {
      const r = await this.api.get<any>('/api/audit', { ...this.params(), skip: this.skip(), take: this.take });
      this.rows.set(r.rows); this.total.set(r.total);
    } catch (e) { this.err.set(errorText(e)); }
    finally { this.busy.set(false); }
  }

  async download() {
    this.busy.set(true); this.err.set('');
    const p = Object.entries(this.params()).filter(([, v]) => v !== null && v !== '').map(([k, v]) => `${k}=${encodeURIComponent(String(v))}`).join('&');
    try { await this.api.download('/api/audit/csv' + (p ? '?' + p : '')); }
    catch (e) { this.err.set(errorText(e)); }
    finally { this.busy.set(false); }
  }
}
