import { Component, ElementRef, Injectable, effect, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { Api, errorText } from '../core/api';
import { ReauthForm } from './reauth-form';
import { ReauthTicket } from './reauth-ticket';

/** One health form or an event's bundle, waiting for the member to confirm who they are and acknowledge the reminder. */
export interface HealthRequest { url: string; mode: 'view' | 'download'; label: string }

const PENDING_KEY = 'sp.health.pending';

/**
 * Opening health forms: every download first asks the member to confirm their identity (password and two-step code, or
 * their linked Google, Microsoft, Apple or Facebook account; good for 10 minutes) and to acknowledge that copies must be
 * destroyed. The server refuses health form downloads without the confirmation (the X-Reauth header).
 */
@Injectable({ providedIn: 'root' })
export class HealthAccess {
  private api = inject(Api);
  private reauth = inject(ReauthTicket);
  readonly pending = signal<HealthRequest | null>(null);
  readonly ticket = this.reauth.ticket;
  /** Set when coming back from a social confirmation, for the dialog to show. */
  readonly notice = this.reauth.notice;

  /** Asks for confirmation (if needed) and the reminder, then opens or downloads the form. */
  open(url: string, mode: 'view' | 'download', label: string) { this.notice.set(''); this.pending.set({ url, mode, label }); }

  confirmed() { return this.reauth.confirmed(); }

  setTicket(r: { ticket: string; expiresAt: string }) { this.reauth.set(r); }

  /** The social confirmation leaves the page; the request waits in this tab's session storage. */
  remember() { sessionStorage.setItem(PENDING_KEY, JSON.stringify(this.pending())); }

  /**
   * Back from a social confirmation (?reauth=code or ?reauthError=1), for health forms or deleting your account: finish it,
   * and reopen the health form request if that's what it was for.
   */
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
  imports: [ReauthForm, FormsModule],
  template: `
  <dialog #dlg class="card" style="max-width:560px;width:95vw;padding:1rem" (close)="closed()">
    @if (access.pending(); as r) {
      <h2 style="margin-top:0">{{ r.label }}</h2>
      @if (access.notice()) { <div class="warn small">{{ access.notice() }}</div> }
      @if (err()) { <div class="error small">{{ err() }}</div> }

      @if (!access.confirmed()) {
        <p>Health forms contain private medical information. Confirm it's you first.</p>
        <app-reauth-form emulatingText="Health forms can't be opened while emulating someone." (leaving)="access.remember()" />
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
  private dlg = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');
  private form = viewChild(ReauthForm);
  err = signal(''); busy = signal(false);
  acknowledged = false;

  constructor() {
    this.access.resume();
    effect(() => {
      const r = this.access.pending();
      const d = this.dlg().nativeElement;
      if (r && !d.open) { this.err.set(''); this.acknowledged = false; d.showModal(); }
      if (!r && d.open) d.close();
    });
  }

  closed() { this.access.pending.set(null); }

  async go(r: HealthRequest) {
    this.err.set(''); this.busy.set(true);
    try {
      await this.access.run(r);
      this.dlg().nativeElement.close();
    } catch (e) {
      // The download asked for a blob, so the server's reason arrives as one.
      let body: any = null;
      if (e instanceof HttpErrorResponse && e.error instanceof Blob) { try { body = JSON.parse(await e.error.text()); } catch { /* not JSON */ } }
      if (body?.reauthRequired) {
        // Back to the identity step; the form appears again once the dialog re-renders.
        this.access.ticket.set(null); this.acknowledged = false;
        setTimeout(() => this.form()?.load('Your confirmation expired. Confirm it\'s you again.'));
      }
      else this.err.set(body?.error ?? errorText(e));
    } finally { this.busy.set(false); }
  }
}
