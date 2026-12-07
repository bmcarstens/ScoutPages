import { Component, computed, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Api, errorText } from '../core/api';
import { HealthAccess } from '../shared/health-access';
import { Auth } from '../core/auth';
import { userTypeLabels } from '../core/enums';

@Component({
  imports: [RouterLink, DatePipe, FormsModule],
  template: `
  <div class="between no-print"><h1>Member roster</h1>
    <div class="actions">
      <input placeholder="Search" [(ngModel)]="q">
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
          <span><a [routerLink]="['/members', a.id]">{{ a.displayName }}</a> <span class="muted small">{{ types[a.userType] }}{{ a.rank ? ' · ' + a.rank : '' }} · {{ a.email }} · signed up {{ a.createdAt | date: 'short' }}</span></span>
          <span class="actions"><button class="small" (click)="approve(a)">Approve</button><button class="small danger" (click)="decline(a)">Decline</button></span>
        </div>
      }
    </div>
  }
  <div class="table-wrap"><table>
    <tr><th>Name</th><th>Type</th><th>Rank</th><th>Scout ID</th><th>Email</th><th>Swim</th><th>Swim date</th><th>Health form</th><th>Form date</th><th class="no-print"></th></tr>
    @for (r of filtered(); track r.id) {
      <tr [style.opacity]="r.isActive ? 1 : .5">
        <td><div class="title-row"><a [routerLink]="['/members', r.id]">{{ r.displayName }}</a>
          <span class="badges">@if (r.isTestAccount) { <span class="badge amber">Test</span> } @if (!r.isApproved) { <span class="badge amber">Awaiting approval</span> }</span></div><div class="muted small">{{ r.unit }}</div></td>
        <td>{{ types[r.userType] }}</td><td>{{ r.rank }}</td><td>{{ r.scoutAccountId }}</td><td>{{ r.email }}</td>
        <td>{{ r.swimClassification }}</td><td>{{ r.swimClassificationDate | date: 'shortDate' }}</td>
        <td>{{ r.healthFormType }}</td><td>{{ r.healthDocumentDate | date: 'shortDate' }}</td>
        <td class="no-print"><div class="actions">
          @if (r.canDownloadHealth) { <button class="small secondary" (click)="health.open('/api/users/' + r.id + '/health-document', 'view', r.displayName + ': health form')">Health form</button> }
          @if (canEmulate(r)) { <button class="small secondary" (click)="emulate(r)">Emulate</button> }
        </div></td>
      </tr>
    }
  </table></div>`,
})
export class MembersPage {
  api = inject(Api);
  health = inject(HealthAccess);
  private auth = inject(Auth);
  rows = signal<any[]>([]);
  err = signal(''); msg = signal('');
  awaiting = signal<any[]>([]);
  q = ''; inactive = false;
  types = userTypeLabels;
  filtered = () => this.rows().filter(r => !this.q || (r.displayName + ' ' + r.email + ' ' + (r.unit ?? '')).toLowerCase().includes(this.q.toLowerCase()));
  canEmulate = (r: any) => r.isActive && r.id !== this.auth.me()?.id && this.auth.has(this.auth.roles.SystemManager) && !this.auth.me()?.emulatedBy;
  ngOnInit() { this.load(); this.loadAwaiting(); }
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
  async load() { try { this.rows.set(await this.api.get('/api/users/roster', { includeInactive: this.inactive })); } catch (e) { this.err.set(errorText(e)); } }
  print() { window.print(); }
}
