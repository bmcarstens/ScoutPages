import { Component, ElementRef, computed, inject, input, signal, viewChild } from '@angular/core';
import { DatePipe, Location } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Api, errorText } from '../core/api';
import { LookupService } from '../core/lookups';
import { userTypeLabels } from '../core/enums';

/**
 * An event's check-in link (Event Managers and the Event Master): the check-in station without signing in, for a
 * locked-down computer at the sign-in table. Shows the link to copy, emails it to addresses or members, makes a new one
 * (the old one stops working) or turns it off.
 */
@Component({
  selector: 'app-kiosk-link',
  imports: [FormsModule, DatePipe],
  template: `
  <button type="button" class="btn secondary small" (click)="open()"
    title="A link that opens the check-in station without signing in, for a locked-down computer at the sign-in table">Check-in link</button>
  <dialog #dlg class="card" style="max-width:560px;width:95vw;padding:1.2rem">
    <h2 style="margin-top:0">Check-in link</h2>
    <p class="small">Opens the check-in station on a computer or tablet at the sign-in table <strong>without signing in</strong>. It can only
      check people in and out of {{ title() }}, and stops working when check-in closes (6 hours after the event ends) or you turn it off.
      Anyone with the link can use it, so only give it to the people running the sign-in table.</p>
    @if (err()) { <div class="error">{{ err() }}</div> }
    @if (msg()) { <div class="ok">{{ msg() }}</div> }
    @if (loading()) { <p class="muted">Loading…</p> }
    @else if (link(); as l) {
      <div class="row" style="align-items:center">
        <input readonly [value]="url()" (focus)="$any($event.target).select()" aria-label="Check-in link">
        <button type="button" class="small" style="flex:0 0 auto" (click)="copy()">{{ copied() ? 'Copied ✓' : 'Copy' }}</button>
      </div>
      <p class="small muted" style="margin-top:.2rem">Works until {{ l.expiresAt | date: 'EEE MMM d, h:mm a' }}@if (l.createdBy) { · made by {{ l.createdBy }} }.</p>

      <h3 style="margin:1rem 0 .3rem">Email it</h3>
      <label>Email addresses <input [(ngModel)]="emails" placeholder="name@example.org, another@example.org" autocomplete="off"></label>
      @if (chosen().length) {
        <div class="chips">
          @for (p of chosen(); track p.id) {
            <span class="chip">{{ p.displayName }}<button type="button" (click)="unpick(p.id)" [attr.aria-label]="'Remove ' + p.displayName">×</button></span>
          }
        </div>
      }
      <input type="search" [ngModel]="who()" (ngModelChange)="who.set($event)" (keydown.enter)="$event.preventDefault(); pickFirst()"
        placeholder="Or type a member's name to add them" aria-label="Add a member" autocomplete="off">
      @if (who().trim()) {
        <ul class="people-results">
          @for (p of matches(); track p.id) {
            <li><button type="button" (click)="pick(p.id)">{{ p.displayName }} <span class="muted small">{{ p.unit || types[p.userType] }}</span></button></li>
          } @empty { <li class="muted small" style="padding:.4rem .6rem">No one else by that name.</li> }
        </ul>
      }
      <div class="actions" style="margin-top:.6rem">
        <button type="button" (click)="send()" [disabled]="busy() || (!emails.trim() && !userIds().length)">Send link</button>
      </div>

      <div class="actions" style="margin-top:1.2rem;justify-content:space-between">
        <span class="actions">
          <button type="button" class="small secondary" (click)="renew()" [disabled]="busy()"
            title="The current link stops working; computers using it need the new one">New link</button>
          <button type="button" class="small danger" (click)="revoke()" [disabled]="busy()">Turn off</button>
        </span>
        <button type="button" class="secondary" (click)="dlg.close()">Close</button>
      </div>
    } @else {
      <p class="small muted">This event doesn't have a check-in link yet.</p>
      <div class="actions">
        <button type="button" (click)="create()" [disabled]="busy()">Make a check-in link</button>
        <button type="button" class="secondary" (click)="dlg.close()">Close</button>
      </div>
    }
  </dialog>`,
  styles: `
    .chips { display: flex; flex-wrap: wrap; gap: .3rem; margin: .2rem 0 .4rem; }
    .chip { display: inline-flex; align-items: center; gap: .2rem; background: var(--bg); border: 1px solid var(--line); border-radius: 999px; padding: .1rem .2rem .1rem .6rem; font-size: .9rem; }
    .chip button { background: none; border: 0; color: var(--muted); cursor: pointer; font-size: 1.05rem; line-height: 1; padding: 0 .3rem; }
    .people-results { list-style: none; margin: .2rem 0 0; padding: .2rem 0; border: 1px solid var(--line); border-radius: 8px; background: var(--card); max-height: 200px; overflow: auto; }
    .people-results button { width: 100%; text-align: left; background: none; border: 0; color: var(--ink); padding: .4rem .6rem; cursor: pointer; font: inherit; }
    .people-results button:hover { background: var(--bg); }
  `,
})
export class KioskLinkDialog {
  private api = inject(Api);
  private lookups = inject(LookupService);
  private location = inject(Location);
  eventId = input.required<number>();
  title = input('this event');
  types = userTypeLabels;

  private dlg = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');
  link = signal<{ id: number; link: string; expiresAt: string; createdBy?: string } | null>(null);
  loading = signal(false); busy = signal(false); err = signal(''); msg = signal(''); copied = signal(false);
  emails = '';
  userIds = signal<number[]>([]);
  who = signal('');

  /** The link's full address, with the unit's /slug/ when the site uses one. */
  url = computed(() => {
    const l = this.link();
    return l ? location.origin + this.location.prepareExternalUrl(l.link) : '';
  });
  chosen = computed(() => {
    const byId = new Map(this.lookups.directory().map(p => [p.id, p]));
    return this.userIds().map(id => byId.get(id)).filter(p => !!p);
  });
  matches = computed(() => {
    const words = this.who().trim().toLowerCase().split(/\s+/).filter(Boolean);
    const picked = new Set(this.userIds());
    return this.lookups.directory()
      .filter(p => !picked.has(p.id) && words.every(w => p.displayName.toLowerCase().split(/[\s-]+/).some(n => n.startsWith(w))))
      .slice(0, 8);
  });

  async open() {
    this.err.set(''); this.msg.set(''); this.copied.set(false);
    this.dlg().nativeElement.showModal();
    this.loading.set(true);
    try {
      this.link.set(await this.api.get(`/api/events/${this.eventId()}/kiosk-link`));
      if (!this.lookups.directory().length) this.lookups.loadDirectory().catch(() => {});
    } catch (e) { this.err.set(errorText(e)); }
    this.loading.set(false);
  }

  private async run(f: () => Promise<string | void>) {
    this.busy.set(true); this.err.set(''); this.msg.set('');
    try { const m = await f(); if (m) this.msg.set(m); } catch (e) { this.err.set(errorText(e)); }
    this.busy.set(false);
  }

  create() { this.run(async () => { this.link.set(await this.api.post(`/api/events/${this.eventId()}/kiosk-link`, {})); }); }

  renew() {
    if (!confirm('Make a new check-in link? The current one stops working, so any computer using it needs the new link.')) return;
    this.run(async () => {
      this.link.set(await this.api.post(`/api/events/${this.eventId()}/kiosk-link`, { renew: true }));
      this.copied.set(false);
      return 'New link made. The old one no longer works.';
    });
  }

  revoke() {
    if (!confirm('Turn off the check-in link? It stops working at once on any computer using it.')) return;
    this.run(async () => {
      await this.api.delete(`/api/events/${this.eventId()}/kiosk-link`);
      this.link.set(null);
      return 'The check-in link is turned off.';
    });
  }

  async copy() {
    try { await navigator.clipboard.writeText(this.url()); this.copied.set(true); setTimeout(() => this.copied.set(false), 2000); }
    catch { this.msg.set('Select the link above and copy it.'); }
  }

  pick(id: number) { this.userIds.update(l => l.includes(id) ? l : [...l, id]); this.who.set(''); }
  unpick(id: number) { this.userIds.update(l => l.filter(x => x !== id)); }
  pickFirst() { const p = this.matches()[0]; if (p) this.pick(p.id); }

  send() {
    const emails = this.emails.split(/[\s,;]+/).map(e => e.trim()).filter(Boolean);
    this.run(async () => {
      const r = await this.api.post(`/api/events/${this.eventId()}/kiosk-link/send`, { emails, userIds: this.userIds() });
      this.emails = ''; this.userIds.set([]);
      return `Check-in link sent to ${r.sent} ${r.sent === 1 ? 'address' : 'addresses'}.`;
    });
  }
}
