import { Component, ElementRef, Injectable, effect, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { Router } from '@angular/router';
import { Api, errorText } from '../core/api';

/** One health form or an event's bundle, waiting for the member to confirm who they are and acknowledge the reminder. */
export interface HealthRequest { url: string; mode: 'view' | 'download'; label: string }

const PENDING_KEY = 'sp.health.pending';

/**
 * Opening health forms: every download first asks the member to confirm their identity (password and two-step code, or
 * their linked Google, Microsoft or Facebook account; good for 10 minutes) and to acknowledge that copies must be
 * destroyed. The server refuses health form downloads without the confirmation (the X-Reauth header).
 */
@Injectable({ providedIn: 'root' })
export class HealthAccess {
  private api = inject(Api);
  readonly pending = signal<HealthRequest | null>(null);
  readonly ticket = signal<{ value: string; expiresAt: number } | null>(null);
  /** Set when coming back from a social confirmation, for the dialog to show. */
  readonly notice = signal('');

  /** Asks for confirmation (if needed) and the reminder, then opens or downloads the form. */
  open(url: string, mode: 'view' | 'download', label: string) { this.notice.set(''); this.pending.set({ url, mode, label }); }

  confirmed() { const t = this.ticket(); return !!t && t.expiresAt - Date.now() > 15_000; }

  setTicket(r: { ticket: string; expiresAt: string }) { this.ticket.set({ value: r.ticket, expiresAt: Date.parse(r.expiresAt) }); }

  /** The social confirmation leaves the page; the request waits in this tab's session storage. */
  remember() { sessionStorage.setItem(PENDING_KEY, JSON.stringify(this.pending())); }

  /** Back from a social confirmation (?reauth=code or ?reauthError=1): finish it and reopen the request. */
  async resume() {
    const params = new URLSearchParams(location.search);
    const code = params.get('reauth'), failed = params.has('reauthError');
    if (!code && !failed) return;
    params.delete('reauth'); params.delete('reauthError');
    const rest = params.toString();
    history.replaceState(history.state, '', location.pathname + (rest ? '?' + rest : '') + location.hash);
    const saved = sessionStorage.getItem(PENDING_KEY);
    sessionStorage.removeItem(PENDING_KEY);
    const request: HealthRequest | null = saved ? JSON.parse(saved) : null;
    if (failed) this.notice.set("That wasn't the account you sign in with here, so your identity wasn't confirmed.");
    else {
      try { this.setTicket(await this.api.post('/api/auth/reauth/exchange', { code })); }
      catch (e) { this.notice.set(errorText(e)); }
    }
    if (request) this.pending.set(request);
  }

  /** Opens or downloads the form with the confirmation. Call straight from a click, so the popup isn't blocked. */
  run(r: HealthRequest) {
    const headers = { 'X-Reauth': this.ticket()!.value };
    return r.mode === 'view' ? this.api.view(r.url, headers) : this.api.download(r.url, false, headers);
  }
}

@Component({
  selector: 'app-health-access',
  imports: [FormsModule],
  template: `
  <dialog #dlg class="card" style="max-width:560px;width:95vw;padding:1rem" (close)="closed()">
    @if (access.pending(); as r) {
      <h2 style="margin-top:0">{{ r.label }}</h2>
      @if (access.notice()) { <div class="warn small">{{ access.notice() }}</div> }
      @if (err()) { <div class="error small">{{ err() }}</div> }

      @if (!access.confirmed()) {
        <p>Health forms contain private medical information. Confirm it's you first.</p>
        @if (options(); as o) {
          @if (o.emulating) {
            <p class="warn small">Health forms can't be opened while emulating someone.</p>
          } @else {
            @if (o.password) {
              @if (!mfa()) {
                <label>Your password <input type="password" [(ngModel)]="password" autocomplete="current-password" (keydown.enter)="confirm()"></label>
              } @else {
                <p class="small">{{ mfa() === 'email' ? 'Enter the code we emailed to ' + sentTo() + '.' : 'Enter the code from your authenticator app.' }}</p>
                <label>{{ recovery ? 'Recovery code' : 'Code' }} <input [(ngModel)]="code" autocomplete="one-time-code" (keydown.enter)="confirm()"></label>
                <div class="actions small">
                  <a href="" (click)="$event.preventDefault(); recovery = !recovery">{{ recovery ? 'Use a code instead' : 'Use a recovery code' }}</a>
                  @if (mfa() === 'email') { <a href="" (click)="$event.preventDefault(); resend()">Send a new code</a> }
                </div>
              }
              <div class="actions" style="margin-top:.6rem">
                <button (click)="confirm()" [disabled]="busy() || (!mfa() ? !password : !code.trim())">Confirm</button>
              </div>
            }
            @if (o.providers.length) {
              <p class="small muted" style="margin:.8rem 0 .3rem">{{ o.password ? 'Or confirm with the account you sign in with:' : 'Sign in again with the account you use here:' }}</p>
              <div class="actions">
                @for (p of o.providers; track p) { <button class="secondary" (click)="social(p)" [disabled]="busy()">Confirm with {{ p }}</button> }
              </div>
            }
            @if (!o.password && !o.providers.length) {
              <p class="warn small">Your account has no password or linked sign-in to confirm with. Set one up on your profile (Security tab).</p>
            }
          }
        } @else { <p class="muted small">Loading…</p> }
      } @else {
        <div class="warn">
          <strong>You're responsible for every copy.</strong> When you're finished with {{ r.mode === 'view' ? 'this form' : 'these forms' }}:
          <ul style="margin:.4rem 0 0">
            <li><strong>Delete every digital copy</strong>: remove the downloaded file (check your Downloads folder, then empty the Recycle Bin or
              Trash) and any copy you saved, emailed or shared.</li>
            <li><strong>Shred every printed copy</strong>, or turn it in to a unit leader who can destroy it.</li>
          </ul>
        </div>
        <label class="check" style="margin-top:.6rem"><input type="checkbox" [(ngModel)]="acknowledged">I'll delete every digital copy and shred or turn in every
          printed copy when I'm done.</label>
        <p class="small muted">Opening health forms is recorded in the unit's audit log.</p>
        <div class="actions" style="margin-top:.6rem">
          <button (click)="go(r)" [disabled]="!acknowledged || busy()">{{ r.mode === 'view' ? 'Open health form' : 'Download health forms' }}</button>
        </div>
      }
      <div class="actions" style="margin-top:.8rem"><button class="secondary" (click)="dlg.close()">Cancel</button></div>
    }
  </dialog>`,
})
export class HealthAccessDialog {
  access = inject(HealthAccess);
  private api = inject(Api);
  private router = inject(Router);
  private dlg = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');
  options = signal<{ password: boolean; mfaMethod: string | null; providers: string[]; emulating: boolean } | null>(null);
  err = signal(''); busy = signal(false);
  mfa = signal<string | null>(null); sentTo = signal('');
  password = ''; code = ''; recovery = false; acknowledged = false;

  constructor() {
    this.access.resume();
    effect(() => {
      const r = this.access.pending();
      const d = this.dlg().nativeElement;
      if (r && !d.open) { this.reset(); d.showModal(); if (!this.access.confirmed()) this.loadOptions(); }
      if (!r && d.open) d.close();
    });
  }

  private reset() { this.err.set(''); this.mfa.set(null); this.password = ''; this.code = ''; this.recovery = false; this.acknowledged = false; }
  closed() { this.access.pending.set(null); this.password = ''; }

  private async loadOptions() {
    this.options.set(null);
    try { this.options.set(await this.api.get('/api/auth/reauth/options')); } catch (e) { this.err.set(errorText(e)); }
  }

  async confirm() {
    this.err.set(''); this.busy.set(true);
    try {
      const r = await this.api.post('/api/auth/reauth', { password: this.password, code: this.mfa() ? this.code.trim() : null, recovery: this.recovery });
      if (r.mfaRequired) { this.mfa.set(r.method); this.sentTo.set(r.sentTo ?? ''); this.code = ''; }
      else { this.access.setTicket(r); this.password = ''; this.code = ''; }
    } catch (e) { this.err.set(errorText(e)); }
    finally { this.busy.set(false); }
  }

  async resend() {
    this.err.set('');
    try { const r = await this.api.post('/api/auth/reauth/email-code'); this.sentTo.set(r.sentTo ?? this.sentTo()); }
    catch (e) { this.err.set(errorText(e)); }
  }

  async social(provider: string) {
    this.err.set(''); this.busy.set(true);
    try {
      const { url } = await this.api.post<{ url: string }>('/api/auth/reauth/social', { provider, returnPath: this.router.url });
      this.access.remember();
      location.assign(url);
    } catch (e) { this.err.set(errorText(e)); this.busy.set(false); }
  }

  async go(r: HealthRequest) {
    this.err.set(''); this.busy.set(true);
    try {
      await this.access.run(r);
      this.dlg().nativeElement.close();
    } catch (e) {
      // The download asked for a blob, so the server's reason arrives as one.
      let body: any = null;
      if (e instanceof HttpErrorResponse && e.error instanceof Blob) { try { body = JSON.parse(await e.error.text()); } catch { /* not JSON */ } }
      if (body?.reauthRequired) { this.access.ticket.set(null); this.reset(); this.loadOptions(); this.err.set('Your confirmation expired. Confirm it\'s you again.'); }
      else this.err.set(body?.error ?? errorText(e));
    } finally { this.busy.set(false); }
  }
}
