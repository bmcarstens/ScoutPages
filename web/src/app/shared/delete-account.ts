import { Component, ElementRef, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, errorText } from '../core/api';
import { Auth } from '../core/auth';
import { LookupService } from '../core/lookups';
import { ReauthForm } from './reauth-form';
import { ReauthTicket } from './reauth-ticket';

const PENDING_KEY = 'sp.deleteAccount.pending';
/** Read by the sign-in page, to say the account was deleted. */
export const DELETED_KEY = 'sp.accountDeleted';

/**
 * The profile's Security tab: deleting your own account. You confirm you mean it, then who you are (signing in again),
 * then the server deactivates the account and removes everything but your email and display name (see
 * DELETE /api/users/me), and you're signed out.
 */
@Component({
  selector: 'app-delete-account',
  imports: [FormsModule, ReauthForm],
  template: `
  <div class="card">
    <h2 style="margin-top:0">Delete my account</h2>
    <p class="small muted">Deletes your account in this unit and signs you out. It can't be undone.</p>
    <button class="danger" (click)="open()" [disabled]="!!auth.me()?.emulatedBy">Delete my account…</button>
    @if (auth.me()?.emulatedBy) { <p class="small muted">Not while emulating someone.</p> }
  </div>

  <dialog #dlg class="card" style="max-width:600px;width:95vw;padding:1rem" (close)="closed()">
    @if (showing()) {
      <h2 style="margin-top:0">Delete my account</h2>
      @if (ticket.notice()) { <div class="warn small">{{ ticket.notice() }}</div> }
      @if (err()) { <div class="error small">{{ err() }}</div> }
      <div class="warn">
        <strong>This can't be undone.</strong> Your account will be deactivated and you'll be signed out everywhere. We'll keep only your
        <strong>email address and display name</strong>, so the unit's past records (event sign-ups, messages and the activity log) still show who
        they were from. Everything else is removed:
        <ul style="margin:.4rem 0 0">
          <li>your profile details: phone, address, birth date, gender, member ID, Member Record, allergies, swim test, rank, {{ groupWord() }} and time zone;</li>
          <li>your profile photo and every health form, deleted from storage;</li>
          <li>your password, two-step verification and linked Google, Microsoft, Apple or Facebook sign-ins;</li>
          <li>your positions, awards and roles;</li>
          <li>your guardian and emergency contact links (a youth member you're a guardian of stays, without you as their guardian).</li>
        </ul>
      </div>
      <p class="small muted">To use the site again later, you'd need to be invited or register again. Messages and posts you wrote stay, under
        your name. To have those removed too, ask the unit's leaders.</p>
      <label class="check"><input type="checkbox" [(ngModel)]="understood">I understand my account will be deleted and this can't be undone.</label>

      @if (understood) {
        @if (!ticket.confirmed()) {
          <p style="margin-bottom:.3rem"><strong>Confirm it's you</strong> by signing in again.</p>
          <app-reauth-form emulatingText="An account can't be deleted while emulating someone." (leaving)="remember()" />
        } @else {
          <div class="actions" style="margin-top:.8rem">
            <button class="danger" (click)="deleteAccount()" [disabled]="busy()">{{ busy() ? 'Deleting…' : 'Delete my account' }}</button>
          </div>
        }
      }
      <div class="actions" style="margin-top:.8rem"><button class="secondary" (click)="dlg.close()" [disabled]="busy()">Cancel</button></div>
    }
  </dialog>`,
})
export class DeleteAccount {
  private api = inject(Api);
  auth = inject(Auth);
  ticket = inject(ReauthTicket);
  private dlg = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');
  showing = signal(false);
  err = signal(''); busy = signal(false);
  understood = false;

  private lookups = inject(LookupService);
  /** Den, patrol or group, by the unit's type. */
  groupWord = () => this.lookups.groupWord().toLowerCase();

  ngAfterViewInit() {
    // Back from confirming with Google, Microsoft, Apple or Facebook: carry on where they were (the app finishes the confirmation).
    if (sessionStorage.getItem(PENDING_KEY)) {
      sessionStorage.removeItem(PENDING_KEY);
      this.understood = true;
      this.open(false);
    }
  }

  open(reset = true) {
    if (reset) { this.understood = false; this.ticket.notice.set(''); }
    this.err.set('');
    this.showing.set(true);
    this.dlg().nativeElement.showModal();
  }

  closed() { this.showing.set(false); }

  /** The social confirmation leaves the page: reopen this dialog when it comes back. */
  remember() { sessionStorage.setItem(PENDING_KEY, '1'); }

  async deleteAccount() {
    this.err.set(''); this.busy.set(true);
    try {
      await this.api.delete('/api/users/me', this.ticket.headers());
      this.ticket.ticket.set(null);
      sessionStorage.setItem(DELETED_KEY, '1');
      this.dlg().nativeElement.close();
      this.auth.logout();
    } catch (e) {
      this.err.set(errorText(e));
      // The confirmation ran out: ask again.
      if ((e as any)?.error?.reauthRequired) this.ticket.ticket.set(null);
    } finally { this.busy.set(false); }
  }
}
