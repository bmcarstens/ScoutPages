import { Component, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Api, errorText } from '../core/api';
import { Auth } from '../core/auth';

/** Any approved member can invite people. User/System Managers' invitations approve the account on sign-up. */
@Component({
  imports: [FormsModule, DatePipe, RouterLink],
  template: `
  <h1>Invite someone</h1>
  @if (err()) { <div class="error">{{ err() }}</div> }
  @if (msg()) { <div class="ok">{{ msg() }}</div> }
  @if (link()) {
    <div class="card">
      <p class="small">The invitation email is on its way. You can also share this link directly; it only works for that email address and expires in 14 days:</p>
      <div class="row" style="align-items:center"><input readonly [value]="link()" (focus)="$any($event.target).select()"><button class="small secondary" style="flex:0 0 auto" (click)="copy()">Copy</button></div>
    </div>
  }
  <form class="card" (ngSubmit)="send()">
    <div class="row">
      <label>Email * <input name="email" type="email" [(ngModel)]="m.email" required></label>
      <label>Name (optional) <input name="name" [(ngModel)]="m.displayName"></label>
    </div>
    <label>Personal note (optional) <textarea name="msg" [(ngModel)]="m.message" maxlength="500" style="min-height:60px"></textarea></label>
    <p class="small muted">{{ manager()
      ? 'Because you are a ' + managerRole() + ', people you invite can use the site as soon as they sign up.'
      : 'After they sign up, a User Manager approves their account before they can see more than public content.' }}</p>
    <button type="submit" [disabled]="busy() || !m.email">Send invitation</button>
  </form>

  <h2>{{ manager() ? 'All invitations' : 'Your invitations' }}</h2>
  <div class="table-wrap"><table>
    <tr><th>Email</th><th>Name</th>@if (manager()) { <th>Invited by</th> }<th>Sent</th><th>Status</th><th></th></tr>
    @for (i of invites(); track i.id) {
      <tr>
        <td>{{ i.email }}</td><td>{{ i.displayName }}</td>@if (manager()) { <td>{{ i.invitedBy }}</td> }
        <td>{{ i.createdAt | date: 'mediumDate' }}</td>
        <td>
          <div class="badges">@switch (i.status) {
            @case ('Accepted') { @if (i.acceptedUserId) { <a class="small" [routerLink]="['/members', i.acceptedUserId]">view</a> } <span class="badge green">Signed up</span> }
            @case ('Expired') { <span class="badge">Expired</span> }
            @default { <span class="badge amber">Open until {{ i.expiresAt | date: 'MMM d' }}</span> }
          }</div>
          @if (i.autoApprove) { <div class="small muted" style="text-align:right">approved on sign-up</div> }
        </td>
        <td>@if (i.status !== 'Accepted') {
          <span class="actions"><button class="small secondary" (click)="resend(i)" [disabled]="busy()">Resend</button>
            <button class="small danger" (click)="revoke(i)" [disabled]="busy()">Revoke</button></span> }</td>
      </tr>
    } @empty { <tr><td colspan="6" class="muted">No invitations yet.</td></tr> }
  </table></div>`,
})
export class InvitePage {
  private api = inject(Api);
  private auth = inject(Auth);
  invites = signal<any[]>([]);
  err = signal(''); msg = signal(''); busy = signal(false);
  link = signal('');
  m = { email: '', displayName: '', message: '' };
  manager = () => this.auth.has(this.auth.roles.UserManager) || this.auth.has(this.auth.roles.SystemManager);
  managerRole = () => this.auth.has(this.auth.roles.UserManager) ? 'User Manager' : 'System Manager';

  ngOnInit() { this.load(); }
  async load() { try { this.invites.set(await this.api.get('/api/invitations')); } catch (e) { this.err.set(errorText(e)); } }

  private async run(f: () => Promise<string>) {
    this.busy.set(true); this.err.set(''); this.msg.set('');
    try { this.msg.set(await f()); await this.load(); } catch (e) { this.err.set(errorText(e)); }
    finally { this.busy.set(false); }
  }

  send() {
    this.run(async () => {
      const r = await this.api.post('/api/invitations', this.m);
      this.link.set(location.origin + r.link);
      const to = this.m.email;
      this.m = { email: '', displayName: '', message: '' };
      return `Invitation sent to ${to}.`;
    });
  }

  resend(i: any) {
    this.run(async () => {
      const r = await this.api.post(`/api/invitations/${i.id}/resend`);
      this.link.set(location.origin + r.link);
      return `A new link was sent to ${i.email}; the old one no longer works.`;
    });
  }

  revoke(i: any) {
    if (!confirm(`Revoke the invitation for ${i.email}? The link stops working.`)) return;
    this.run(async () => { await this.api.delete(`/api/invitations/${i.id}`); this.link.set(''); return 'Invitation revoked.'; });
  }

  copy() { navigator.clipboard?.writeText(this.link()); this.msg.set('Link copied.'); }
}
