import { Component, inject, signal } from '@angular/core';
import { Api, errorText } from '../core/api';
import { BrandingService } from '../core/branding';
import { UnitService } from '../core/unit';

/**
 * "Add to my calendar" on the Events page: the member's own calendar feed (iCalendar .ics) to subscribe to in Outlook,
 * Google Calendar, Apple Calendar or any calendar app that takes a feed address, and the unit's public feed to share.
 */
@Component({
  selector: 'app-calendar-feed',
  template: `
  <button type="button" class="btn secondary" (click)="open(dlg)">Add to my calendar</button>
  <dialog #dlg class="card" style="max-width:620px;width:95vw;padding:1rem">
    <h2 style="margin-top:0">Add to my calendar</h2>
    @if (err()) { <div class="error">{{ err() }}</div> }
    @if (feed(); as f) {
      <p class="small">Your own calendar of this unit's events: the ones for you and your youth members, with your family's responses and event
        positions. It updates on its own (most calendar apps check every few hours). The address is yours alone, so don't share it.</p>
      <div class="row" style="align-items:center;gap:.4rem">
        <input readonly [value]="f" (focus)="$any($event.target).select()" aria-label="Your calendar feed address" style="flex:1 1 auto">
        <button type="button" class="small" (click)="copy(f)">{{ copied() === f ? 'Copied' : 'Copy' }}</button>
      </div>
      <div class="actions" style="margin-top:.6rem;flex-wrap:wrap">
        <a class="btn small" [href]="webcal(f)">Subscribe (Apple, Outlook desktop)</a>
        <a class="btn small secondary" [href]="google(f)" target="_blank" rel="noopener">Google Calendar</a>
        <a class="btn small secondary" [href]="outlook(f, 'outlook.live.com')" target="_blank" rel="noopener">Outlook.com</a>
        <a class="btn small secondary" [href]="outlook(f, 'outlook.office.com')" target="_blank" rel="noopener">Outlook (work or school)</a>
      </div>
      <p class="small muted">Other apps: paste the address where they ask for a calendar from the web, a subscription or an internet calendar (.ics).</p>
      <h3>Public events</h3>
      <p class="small muted">Anyone can use this one: it has only the events marked public.</p>
      <div class="row" style="align-items:center;gap:.4rem">
        <input readonly [value]="publicFeed" (focus)="$any($event.target).select()" aria-label="Public calendar feed address" style="flex:1 1 auto">
        <button type="button" class="small secondary" (click)="copy(publicFeed)">{{ copied() === publicFeed ? 'Copied' : 'Copy' }}</button>
      </div>
      <p class="small muted" style="margin-top:1rem">Shared your address by mistake?
        <a href="" (click)="$event.preventDefault(); reset()">Get a new address</a> (calendars using the old one stop updating).</p>
    } @else if (!err()) { <p class="muted">Loading…</p> }
    <div class="actions" style="margin-top:.6rem"><button type="button" class="secondary" (click)="dlg.close()">Close</button></div>
  </dialog>`,
})
export class CalendarFeed {
  private api = inject(Api);
  private units = inject(UnitService);
  private branding = inject(BrandingService);
  feed = signal<string | null>(null);
  err = signal('');
  copied = signal('');
  /** The unit's public feed (the unit by ?org= on a multi-unit site). */
  publicFeed = `${location.origin}/api/calendar/public.ics` + (this.units.multi && this.units.unit() ? `?org=${encodeURIComponent(this.units.unit()!.slug)}` : '');

  async open(dlg: HTMLDialogElement) {
    dlg.showModal();
    if (this.feed()) return;
    try { this.feed.set(this.address((await this.api.get<{ token: string }>('/api/calendar/token')).token)); }
    catch (e) { this.err.set(errorText(e)); }
  }

  async reset() {
    if (!confirm('Get a new feed address? Calendars subscribed to the old one stop updating until you subscribe again.')) return;
    try { this.feed.set(this.address((await this.api.post<{ token: string }>('/api/calendar/token/reset')).token)); }
    catch (e) { this.err.set(errorText(e)); }
  }

  private address = (token: string) => `${location.origin}/api/calendar/feed/${token}.ics`;
  webcal = (url: string) => url.replace(/^https?:/, 'webcal:');
  google = (url: string) => `https://calendar.google.com/calendar/render?cid=${encodeURIComponent(this.webcal(url))}`;
  outlook = (url: string, host: string) =>
    `https://${host}/calendar/0/addfromweb?url=${encodeURIComponent(url)}&name=${encodeURIComponent(this.branding.shown().siteName)}`;

  async copy(text: string) {
    try { await navigator.clipboard.writeText(text); this.copied.set(text); setTimeout(() => this.copied.set(''), 2000); }
    catch { this.err.set('Copy the address by selecting it.'); }
  }
}
