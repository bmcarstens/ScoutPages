import { Injectable, signal } from '@angular/core';

/**
 * The current identity confirmation (see ReauthForm): a ticket good for about 10 minutes, sent as the X-Reauth header on
 * health form downloads and when deleting your account.
 */
@Injectable({ providedIn: 'root' })
export class ReauthTicket {
  readonly ticket = signal<{ value: string; expiresAt: number } | null>(null);
  /** Why a social confirmation didn't work, for the dialog that asked for it. */
  readonly notice = signal('');

  /** There's a confirmation with more than a few seconds left. */
  confirmed() { const t = this.ticket(); return !!t && t.expiresAt - Date.now() > 15_000; }
  set(r: { ticket: string; expiresAt: string }) { this.ticket.set({ value: r.ticket, expiresAt: Date.parse(r.expiresAt) }); }
  headers(): Record<string, string> { const t = this.ticket(); return t ? { 'X-Reauth': t.value } : {}; }
}
