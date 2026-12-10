import { Component, inject, signal } from '@angular/core';
import { DatePipe, Location } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Api, errorText } from '../core/api';
import { Auth } from '../core/auth';
import { userTypeLabels, userTypeOptions, userTypeRank } from '../core/enums';

/**
 * Any approved member can invite people. User/System Managers' invitations approve the account on sign-up, and they can
 * invite many people from a CSV file. Managers and Youth Protection Officers see every invitation.
 */
@Component({
  imports: [FormsModule, DatePipe, RouterLink],
  template: `
  <h1>Invite someone</h1>
  @if (err()) { <div class="error">{{ err() }}</div> }
  @if (msg()) { <div class="ok">{{ msg() }}</div> }
  @if (link()) {
    <div class="card">
      <p class="small">@if (linkFromList()) { The invitation link, to share directly. It only works for that email address: }
        @else { The invitation email is on its way. You can also share this link directly; it only works for that email address and expires in 14 days: }</p>
      <div class="row" style="align-items:center"><input readonly [value]="link()" (focus)="$any($event.target).select()"><button class="small secondary" style="flex:0 0 auto" (click)="copy()">Copy</button></div>
    </div>
  }
  <form class="card" (ngSubmit)="send()">
    <div class="row">
      <label>Email * <input name="email" type="email" [(ngModel)]="m.email" required></label>
      <label>Name (optional) <input name="name" [(ngModel)]="m.displayName"></label>
      <label>Member type *
        <select name="userType" [(ngModel)]="m.userType" required>
          <option [ngValue]="null" disabled>Choose…</option>
          @for (t of typeOptions(); track t.value) { <option [ngValue]="t.value">{{ t.label }}</option> }
        </select></label>
    </div>
    <p class="small muted">They sign up as this type and can't change it. You can invite your own type or less.</p>
    <label>Personal note (optional) <textarea name="msg" [(ngModel)]="m.message" maxlength="500" style="min-height:60px"></textarea></label>
    <p class="small muted">{{ unitAutoApprove()
      ? 'This unit approves new members as they register, so people you invite can use the site as soon as they sign up.'
      : manager()
      ? 'Because you are a ' + managerRole() + ', people you invite can use the site as soon as they sign up.'
      : 'After they sign up, a User Manager approves their account before they can see more than public content.' }}</p>
    <button type="submit" [disabled]="busy() || !m.email || !m.userType">Send invitation</button>
  </form>

  @if (manager()) {
    <div class="card">
      <h2 style="margin-top:0">Invite many people from a CSV file</h2>
      <p class="small muted">One person per row. Columns: <b>email</b> and <b>name</b> (a header row is optional; "First Name" and
        "Last Name" columns work too). Up to 500 people per file. People who already have an account or an open invitation are skipped.
        <a href="" (click)="$event.preventDefault(); sample()">Download a sample file</a></p>
      <div class="row" style="align-items:end">
        <label>CSV file <input #csvInput type="file" accept=".csv,text/csv" (change)="pick($any($event.target).files?.[0])"></label>
      </div>
      <label>Member type for everyone in the file *
        <select [(ngModel)]="bulkType" (ngModelChange)="bulk.set(null); importCsv(false)">
          <option [ngValue]="null" disabled>Choose…</option>
          @for (t of typeOptions(); track t.value) { <option [ngValue]="t.value">{{ t.label }}</option> }
        </select></label>
      <label>Personal note for everyone (optional) <textarea [(ngModel)]="bulkMessage" maxlength="500" style="min-height:60px"></textarea></label>
      @if (bulk(); as b) {
        <p class="small">
          @if (b.sent) { <b>{{ b.sent }}</b> invitation{{ b.sent === 1 ? '' : 's' }} sent. }
          @else { <b>{{ b.toInvite }}</b> {{ b.toInvite === 1 ? 'person' : 'people' }} will be invited. }
          @if (b.skipped) { {{ b.skipped }} skipped. }
        </p>
        <div class="table-wrap" style="max-height:320px;overflow:auto"><table>
          <tr><th>Line</th><th>Email</th><th>Name</th><th>Result</th></tr>
          @for (r of b.rows; track r.line) {
            <tr>
              <td>{{ r.line }}</td><td>{{ r.email }}</td><td>{{ r.name }}</td>
              <td>@switch (r.status) {
                @case ('sent') { <span class="badge green">Sent</span> }
                @case ('invite') { <span class="badge">Will invite</span> }
                @default { <span class="badge amber">Skipped</span> <span class="small muted">{{ r.reason }}</span> }
              }</td>
            </tr>
          } @empty { <tr><td colspan="4" class="muted">No people found in the file.</td></tr> }
        </table></div>
      }
      <div class="actions" style="margin-top:8px">
        @if (bulk() && !bulk().sent && bulk().toInvite) {
          <button (click)="importCsv(true)" [disabled]="busy() || !bulkType">Send {{ bulk().toInvite }} invitation{{ bulk().toInvite === 1 ? '' : 's' }}</button>
        }
        @if (file()) { <button class="secondary" (click)="clearCsv(csvInput)" [disabled]="busy()">Clear</button> }
      </div>
    </div>
  }

  <h2>{{ seesAll() ? 'All invitations' : 'Your invitations' }}</h2>
  <div class="table-wrap"><table>
    <tr><th>Email</th><th>Name</th><th>Type</th>@if (seesAll()) { <th>Invited by</th> }<th>Sent</th><th>Status</th><th></th></tr>
    @for (i of invites(); track i.id) {
      <tr>
        <td>{{ i.email }}</td><td>{{ i.displayName }}@if (i.isContactClaim) { <div><span class="badge" title="Listed as an emergency contact: signing up claims that account">Emergency contact</span></div> }</td>
        <td>{{ i.userType ? typeLabels[i.userType] : 'Any' }}</td>@if (seesAll()) { <td>{{ i.invitedBy }}</td> }
        <td>{{ i.createdAt | date: 'mediumDate' }}</td>
        <td>
          <div class="badges">@switch (i.status) {
            @case ('Accepted') { @if (i.acceptedUserId) { <a class="small" [routerLink]="['/members', i.acceptedUserId]">view</a> } <span class="badge green">Signed up</span> }
            @case ('Expired') { <span class="badge">Expired</span> }
            @default { <span class="badge amber">Open until {{ i.expiresAt | date: 'MMM d' }}</span> }
          }</div>
          @if (i.autoApprove) { <div class="small muted" style="text-align:right">approved on sign-up</div> }
        </td>
        <td>@if (i.status !== 'Accepted' && i.canManage) {
          <span class="actions">
            @if (i.status === 'Open') {
              <!-- Copies the link that was emailed (to share by text or chat); only invitations sent since links are kept have one. -->
              <button type="button" class="small secondary icon-btn" (click)="copyLink(i)" [disabled]="busy() || !i.canCopyLink"
                [title]="i.canCopyLink ? (copiedId() === i.id ? 'Copied' : 'Copy the invitation link') : 'Sent before links were kept: resend it for a link to copy'"
                [attr.aria-label]="'Copy the invitation link for ' + i.email">
                @if (copiedId() === i.id) { <span aria-hidden="true">✓</span> }
                @else { <svg viewBox="0 0 24 24" width="16" height="16" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
                  <rect x="9" y="9" width="12" height="12" rx="2"/><path d="M5 15H4a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2h9a2 2 0 0 1 2 2v1"/></svg> }
              </button>
            }
            <button class="small secondary" (click)="resend(i)" [disabled]="busy()">Resend</button>
            <button class="small danger" (click)="revoke(i)" [disabled]="busy()">Revoke</button></span> }</td>
      </tr>
    } @empty { <tr><td colspan="7" class="muted">No invitations yet.</td></tr> }
  </table></div>`,
  styles: `.icon-btn { display: inline-flex; align-items: center; justify-content: center; min-width: 2.1rem; }`,
})
export class InvitePage {
  private api = inject(Api);
  private auth = inject(Auth);
  invites = signal<any[]>([]);
  err = signal(''); msg = signal(''); busy = signal(false);
  link = signal('');
  /** The link box shows a link copied from the list (not one just sent). */
  linkFromList = signal(false);
  private location = inject(Location);
  /** The full address of a link path from the server, with the unit's /slug/ when the site uses one. */
  private full = (path: string) => location.origin + this.location.prepareExternalUrl(path);
  m: { email: string; displayName: string; message: string; userType: number | null } = { email: '', displayName: '', message: '', userType: null };
  typeLabels = userTypeLabels;
  /** Member types an invitation from you can be for: your own (as you have access) or less. */
  typeOptions = () => userTypeOptions.filter(t => userTypeRank(t.value) <= userTypeRank(this.auth.me()?.userType ?? 0));
  /** The member type everyone in a CSV file is invited as. */
  bulkType: number | null = null;
  manager = () => this.auth.has(this.auth.roles.UserManager) || this.auth.has(this.auth.roles.SystemManager);
  seesAll = () => this.manager() || this.auth.isYpo();
  file = signal<File | null>(null);
  bulk = signal<any>(null);
  bulkMessage = '';
  managerRole = () => this.auth.has(this.auth.roles.UserManager) ? 'User Manager' : 'System Manager';

  /** The unit approves everyone who registers (Admin > Unit > Sign-in). */
  unitAutoApprove = signal(false);
  /** The invitation whose link was just copied (its button shows a tick for a moment). */
  copiedId = signal<number | null>(null);

  async ngOnInit() {
    this.load();
    try { this.unitAutoApprove.set((await this.api.get('/api/invitations/settings')).unitAutoApprove); } catch { /* the usual wording stays */ }
  }

  /** Copies an open invitation's link. If the browser won't allow it, the link is shown above to copy by hand. */
  async copyLink(i: any) {
    this.err.set(''); this.msg.set('');
    try {
      const url = this.full((await this.api.get(`/api/invitations/${i.id}/link`)).link);
      try {
        await navigator.clipboard.writeText(url);
        this.copiedId.set(i.id); setTimeout(() => { if (this.copiedId() === i.id) this.copiedId.set(null); }, 2000);
        this.msg.set(`Invitation link for ${i.email} copied. It only works for that email address.`);
      } catch {
        this.link.set(url); this.linkFromList.set(true);
        this.msg.set(`Here's the invitation link for ${i.email}: copy it from the box above.`);
      }
    } catch (e) { this.err.set(errorText(e)); }
  }
  async load() { try { this.invites.set(await this.api.get('/api/invitations')); } catch (e) { this.err.set(errorText(e)); } }

  private async run(f: () => Promise<string>) {
    this.busy.set(true); this.err.set(''); this.msg.set('');
    try { this.msg.set(await f()); await this.load(); } catch (e) { this.err.set(errorText(e)); }
    finally { this.busy.set(false); }
  }

  send() {
    this.run(async () => {
      const r = await this.api.post('/api/invitations', this.m);
      this.link.set(this.full(r.link)); this.linkFromList.set(false);
      const to = this.m.email;
      this.m = { email: '', displayName: '', message: '', userType: this.m.userType };
      return `Invitation sent to ${to}.`;
    });
  }

  resend(i: any) {
    this.run(async () => {
      const r = await this.api.post(`/api/invitations/${i.id}/resend`);
      this.link.set(this.full(r.link)); this.linkFromList.set(false);
      return `A new link was sent to ${i.email}; the old one no longer works.`;
    });
  }

  revoke(i: any) {
    if (!confirm(`Revoke the invitation for ${i.email}? The link stops working.`)) return;
    this.run(async () => { await this.api.delete(`/api/invitations/${i.id}`); this.link.set(''); return 'Invitation revoked.'; });
  }

  pick(f: File | undefined) {
    this.file.set(f ?? null); this.bulk.set(null);
    if (f) this.importCsv(false); // once a member type is chosen
  }

  /** Checks the file (send=false) or sends the invitations. */
  importCsv(send: boolean) {
    const f = this.file();
    if (!f) return;
    if (!this.bulkType) return; // checked when the member type is chosen
    this.run(async () => {
      const r = await this.api.upload(`/api/invitations/import?send=${send}`, f,
        { message: this.bulkMessage.trim() || null, userType: String(this.bulkType) });
      this.bulk.set(r);
      if (send) return `${r.sent} invitation${r.sent === 1 ? '' : 's'} sent.`;
      return r.toInvite ? 'Check the list below, then send.' : 'Nobody in this file can be invited.';
    });
  }

  clearCsv(input: HTMLInputElement) { input.value = ''; this.file.set(null); this.bulk.set(null); this.bulkMessage = ''; }

  sample() {
    const csv = ['email,name', 'jane.doe@example.com,Jane Doe', 'john.smith@example.com,John Smith', ''].join('\r\n');
    const a = document.createElement('a');
    a.href = URL.createObjectURL(new Blob([csv], { type: 'text/csv' }));
    a.download = 'invitations.csv'; a.click();
    setTimeout(() => URL.revokeObjectURL(a.href), 10000);
  }

  copy() { navigator.clipboard?.writeText(this.link()); this.msg.set('Link copied.'); }
}
