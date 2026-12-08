import { Component, OnDestroy, computed, effect, inject, signal, untracked } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Api, errorText } from '../core/api';
import { HealthAccess } from '../shared/health-access';
import { Auth } from '../core/auth';
import { UserType, userTypeLabels, userTypePlurals } from '../core/enums';
import { BrandingService } from '../core/branding';
import { LookupService } from '../core/lookups';

type GroupBy = '' | 'type' | 'unit' | 'rank' | 'swim' | 'health';
const PAGE_SIZES = [25, 50, 100, 0]; // 0 = all
const PREFS_KEY = 'roster.view';

@Component({
  imports: [RouterLink, DatePipe, FormsModule],
  template: `
  <div class="between no-print"><h1>Member roster</h1>
    <div class="actions">
      <input type="search" placeholder="Search name, email, rank, type…" [ngModel]="q()" (ngModelChange)="q.set($event); page.set(1)" aria-label="Search the roster">
      <label style="flex:0 0 auto;margin:0">Group by
        <select [ngModel]="groupBy()" (ngModelChange)="setGroup($event)">
          <option value="">None</option><option value="type">Member type</option><option value="unit">{{ lookups.groupWord() }}</option>
          <option value="rank">Rank</option><option value="swim">Swim classification</option><option value="health">Health form</option>
        </select></label>
      <label class="check" style="flex:0 0 auto"><input type="checkbox" [(ngModel)]="inactive" (change)="load()">Inactive</label>
      <button class="small" style="flex:0 0 auto" (click)="print()">Print</button>
    </div>
  </div>
  @if (err()) { <div class="error">{{ err() }}</div> }
  @if (msg()) { <div class="ok">{{ msg() }}</div> }
  @if (awaiting().length) {
    <div class="card no-print" style="border-color:var(--amber)">
      <h2 style="margin-top:0">Waiting for approval ({{ awaiting().length }})</h2>
      <p class="small muted">They can sign in but only see public content until approved.</p>
      @for (a of awaiting(); track a.id) {
        <div class="between" style="border-top:1px solid var(--line);padding:.4rem 0">
          <span><a [routerLink]="['/members', a.id]">{{ a.displayName }}</a> <span class="muted small">{{ types[a.userType] }}{{ a.rank ? ' · ' + a.rank : '' }}{{ a.email ? ' · ' + a.email : '' }} · signed up {{ a.createdAt | date: 'short' }}</span></span>
          <span class="actions"><button class="small" (click)="approve(a)">Approve</button><button class="small danger" (click)="decline(a)">Decline</button></span>
        </div>
      }
    </div>
  }
  <div class="table-wrap"><table>
    <tr><th>Name</th><th>Type</th><th>Rank</th><th>Birthday / age</th><th>{{ brand.memberIdLabel() }}</th><th>Email</th><th>Swim</th><th>Swim date</th><th>Health form</th><th>Form date</th><th class="no-print"></th></tr>
    @for (x of shown(); track x.row.id) {
      @if (x.group != null) {
        <tr class="group-row"><th colspan="11" style="text-align:left;background:var(--line, #eee)">{{ x.group }} <span class="muted small">({{ x.count }})</span></th></tr>
      }
      @let r = x.row;
      <tr [style.opacity]="r.isActive ? 1 : .5">
        <td><div class="title-row">
          @if (r.photoDocumentId && photos()[r.photoDocumentId]) { <img class="avatar" [src]="photos()[r.photoDocumentId]" alt="" style="width:32px;height:32px"> }
          @else if (r.positionIconUrl) { <img class="avatar position-avatar" [src]="r.positionIconUrl" alt="" style="width:32px;height:32px"> }
          @else { <span class="avatar" aria-hidden="true" style="width:32px;height:32px;display:inline-flex;align-items:center;justify-content:center;font-size:.8rem;color:var(--muted);flex:0 0 auto">{{ initials(r.displayName) }}</span> }
          <a [routerLink]="['/members', r.id]">{{ r.displayName }}</a>
          <span class="badges">@if (r.isTestAccount) { <span class="badge amber">Test</span> }
            @if (r.locked) { <span class="badge red" title="Too many wrong passwords or codes. Open the member's Security tab to unlock.">Locked</span> }
            @if (r.isContactOnly) { <span class="badge" title="Added as someone's emergency contact; hasn't claimed an account">Emergency contact only</span> }
            @else if (!r.isApproved) { <span class="badge amber">Awaiting approval</span> }</span></div><div class="muted small">{{ r.unit }}</div></td>
        <td>{{ types[r.userType] }}</td>
        <td>@if (r.rank) { <span class="title-row">@if (r.rankIconUrl) { <img class="patch" [src]="r.rankIconUrl" alt=""> }{{ r.rank }}</span> }</td>
        <!-- A youth member's birthday is only for User Managers and Youth Protection Officers, and never printed: the age is. -->
        <td>@if (r.dateOfBirth) { <span [class.no-print]="r.userType === UT.Scout">{{ r.dateOfBirth | date: 'mediumDate' }}</span> }
          @if (r.age != null) { <span class="muted small">{{ r.dateOfBirth ? ' · ' : '' }}age {{ r.age }}</span> }</td>
        <td>{{ r.scoutAccountId }}</td>
        <!-- Youth Protection: a youth member's email is only for User Managers and Youth Protection Officers, and never printed. -->
        <td>@if (r.contactHidden) { <span class="muted small" title="Youth protection">hidden</span> }
          @else { <span [class.no-print]="r.userType === UT.Scout">{{ r.email }}</span>@if (r.email && !r.emailConfirmed) { <span class="muted small no-print"> (unconfirmed)</span> } }</td>
        <td>{{ r.swimClassification }}</td><td>{{ r.swimClassificationDate | date: 'shortDate' }}</td>
        <td>{{ r.healthFormType }}</td><td>{{ r.healthDocumentDate | date: 'shortDate' }}</td>
        <td class="no-print"><div class="actions">
          @if (r.canDownloadHealth) { <button class="small secondary" (click)="health.open('/api/users/' + r.id + '/health-document', 'view', r.displayName + ': health form')">Health form</button> }
          @if (canEmulate(r)) { <button class="small secondary" (click)="emulate(r)">Emulate</button> }
        </div></td>
      </tr>
    } @empty { <tr><td colspan="11" class="muted">{{ q() ? 'Nobody matches “' + q() + '”.' : 'No members.' }}</td></tr> }
  </table></div>
  <div class="between no-print" style="margin-top:.5rem;flex-wrap:wrap;gap:.5rem">
    <span class="muted small">@if (filtered().length) { Showing {{ first() + 1 }}–{{ first() + pageRows().length }} of {{ filtered().length }} } @else { 0 members }</span>
    <span class="actions">
      <label style="margin:0">Per page
        <select [ngModel]="pageSize()" (ngModelChange)="setPageSize(+$event)">@for (n of pageSizes; track n) { <option [ngValue]="n">{{ n || 'All' }}</option> }</select></label>
      @if (pages() > 1) {
        <button class="small secondary" (click)="page.set(1)" [disabled]="page() === 1" aria-label="First page">«</button>
        <button class="small secondary" (click)="page.set(page() - 1)" [disabled]="page() === 1">Previous</button>
        <span class="small">Page {{ page() }} of {{ pages() }}</span>
        <button class="small secondary" (click)="page.set(page() + 1)" [disabled]="page() === pages()">Next</button>
        <button class="small secondary" (click)="page.set(pages())" [disabled]="page() === pages()" aria-label="Last page">»</button>
      }
    </span>
  </div>`,
})
export class MembersPage implements OnDestroy {
  brand = inject(BrandingService);
  lookups = inject(LookupService);
  api = inject(Api);
  health = inject(HealthAccess);
  private auth = inject(Auth);
  rows = signal<any[]>([]);
  err = signal(''); msg = signal('');
  awaiting = signal<any[]>([]);
  inactive = false;
  types = userTypeLabels;
  UT = UserType;
  pageSizes = PAGE_SIZES;
  q = signal('');
  page = signal(1);
  // The grouping and page size are remembered in this browser.
  private prefs = (() => { try { return JSON.parse(localStorage.getItem(PREFS_KEY) ?? '{}'); } catch { return {}; } })();
  groupBy = signal<GroupBy>(this.prefs.groupBy ?? '');
  pageSize = signal<number>(PAGE_SIZES.includes(this.prefs.pageSize) ? this.prefs.pageSize : 50);
  /** While printing: every member, not just this page. */
  printing = signal(false);
  /** Photos loaded so far (object URLs by document id), for the rows on screen. */
  photos = signal<Record<number, string>>({});
  initials = (name: string) => name.split(/\s+/).filter(Boolean).slice(0, 2).map(w => w[0].toUpperCase()).join('');

  /** Search across what's shown: name, email, type, rank, unit, member ID, swim classification and health form. */
  filtered = computed(() => {
    const words = this.q().toLowerCase().split(/\s+/).filter(Boolean);
    const rows = words.length ? this.rows().filter(r => {
      const text = [r.displayName, r.email, this.types[r.userType], r.rank, r.unit, r.scoutAccountId, r.swimClassification, r.healthFormType]
        .filter(Boolean).join(' ').toLowerCase();
      return words.every(w => text.includes(w));
    }) : this.rows();
    const g = this.groupBy();
    if (!g) return rows;
    // Groups in a sensible order (member type, rank and swim by their order, others A–Z; "none" last), members keep theirs.
    const order = (r: any) => this.groupOrder(g, r);
    return rows.map((r, i) => ({ r, i, o: order(r) }))
      .sort((a, b) => a.o[0] - b.o[0] || String(a.o[1]).localeCompare(String(b.o[1])) || a.i - b.i).map(x => x.r);
  });
  pages = computed(() => this.pageSize() ? Math.max(1, Math.ceil(this.filtered().length / this.pageSize())) : 1);
  first = computed(() => this.printing() || !this.pageSize() ? 0 : (Math.min(this.page(), this.pages()) - 1) * this.pageSize());
  pageRows = computed(() => this.printing() || !this.pageSize() ? this.filtered() : this.filtered().slice(this.first(), this.first() + this.pageSize()));
  /** The page's rows, with a heading before the first member of each group (repeated at the top of a page). */
  shown = computed(() => {
    const g = this.groupBy();
    const counts = new Map<string, number>();
    if (g) for (const r of this.filtered()) { const k = this.groupLabel(g, r); counts.set(k, (counts.get(k) ?? 0) + 1); }
    let last: string | null = null;
    return this.pageRows().map(row => {
      const label = g ? this.groupLabel(g, row) : null;
      const header = label != null && label !== last ? label : null;
      last = label;
      return { row, group: header, count: header ? counts.get(header) : 0 };
    });
  });

  private groupLabel(g: GroupBy, r: any): string {
    switch (g) {
      case 'type': return userTypePlurals[r.userType] ?? 'Other';
      case 'unit': return r.unit || `No ${this.lookups.groupWord().toLowerCase()}`;
      case 'rank': return r.rank || (r.userType === UserType.Scout ? 'No rank' : 'Adults (no rank)');
      case 'swim': return r.swimClassification || 'No swim test';
      case 'health': return r.healthFormType || 'No health form';
      default: return '';
    }
  }
  /** [order, tie-break name]: known values first in their order, then the "none" group. */
  private groupOrder(g: GroupBy, r: any): [number, string] {
    const none = 1e6;
    switch (g) {
      case 'type': return [r.userType, ''];
      case 'unit': return [r.unit ? 0 : none, r.unit ?? ''];
      case 'rank': {
        const rank = this.lookups.data().ranks.find(x => x.id === r.rankId);
        return [r.rank ? (rank?.ordinal ?? none - 2) : r.userType === UserType.Scout ? none - 1 : none, r.rank ?? ''];
      }
      case 'swim': {
        const s = this.lookups.data().swimClassifications.find(x => x.title === r.swimClassification);
        return [r.swimClassification ? (s?.ordinal ?? none - 1) : none, r.swimClassification ?? ''];
      }
      case 'health': return [r.healthFormType ? 0 : none, r.healthFormType ?? ''];
      default: return [0, ''];
    }
  }

  constructor() {
    // Load the photos of the members on screen (once each).
    effect(() => {
      const ids = this.pageRows().map(r => r.photoDocumentId).filter((id: number | null) => !!id) as number[];
      untracked(() => {
        for (const id of ids) {
          if (this.photos()[id] || this.loading.has(id)) continue;
          this.loading.add(id);
          this.api.imageUrl(id).then(u => this.photos.update(x => ({ ...x, [id]: u }))).catch(() => {});
        }
      });
    });
  }
  private loading = new Set<number>();

  setGroup(g: GroupBy) { this.groupBy.set(g); this.page.set(1); this.savePrefs(); }
  setPageSize(n: number) { this.pageSize.set(n); this.page.set(1); this.savePrefs(); }
  private savePrefs() { try { localStorage.setItem(PREFS_KEY, JSON.stringify({ groupBy: this.groupBy(), pageSize: this.pageSize() })); } catch {} }
  canEmulate = (r: any) => r.isActive && r.id !== this.auth.me()?.id && this.auth.has(this.auth.roles.SystemManager) && !this.auth.me()?.emulatedBy;
  ngOnInit() { this.load(); this.loadAwaiting(); if (!this.lookups.data().ranks.length) this.lookups.load().catch(() => {}); }
  ngOnDestroy() { for (const u of Object.values(this.photos())) URL.revokeObjectURL(u); }
  loadAwaiting() {
    if (this.auth.has(this.auth.roles.UserManager)) this.api.get('/api/users/pending-approval').then(r => this.awaiting.set(r)).catch(() => {});
  }
  async approve(a: any) {
    this.err.set(''); this.msg.set('');
    try { await this.api.post(`/api/users/${a.id}/approve`); this.msg.set(`${a.displayName} approved.`); this.loadAwaiting(); this.load(); }
    catch (e) { this.err.set(errorText(e)); }
  }
  async decline(a: any) {
    if (!confirm(`Decline ${a.displayName}? Their account is deactivated and hidden.`)) return;
    this.err.set(''); this.msg.set('');
    try { await this.api.delete(`/api/users/${a.id}`); this.msg.set(`${a.displayName} declined.`); this.loadAwaiting(); this.load(); }
    catch (e) { this.err.set(errorText(e)); }
  }
  async emulate(r: any) {
    if (!confirm(`Sign in as ${r.displayName}? You'll see and do exactly what they can, and it's recorded in the audit log.`)) return;
    this.err.set('');
    try { await this.auth.emulate(r.id); } catch (e) { this.err.set(errorText(e)); }
  }
  async load() { try { this.rows.set(await this.api.get('/api/users/roster', { includeInactive: this.inactive })); this.page.set(1); } catch (e) { this.err.set(errorText(e)); } }
  /** Prints everyone who matches the search (every page), in the chosen grouping. */
  print() {
    this.printing.set(true);
    setTimeout(() => { window.print(); this.printing.set(false); });
  }
}
