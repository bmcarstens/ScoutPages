import { Component, inject, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { Api, errorText } from '../core/api';
import { Auth } from '../core/auth';
import { BrandingService } from '../core/branding';
import { UnitService } from '../core/unit';

/** A private calendar feed: the member's own (userId null) or one of their youth members'. */
interface Feed { userId: number | null; name: string; url: string }

/**
 * "Add to my calendar" on the Events page: the member's own calendar feed (iCalendar .ics) to subscribe to in Outlook,
 * Google Calendar, Apple Calendar or any calendar app that takes a feed address, a feed for each youth member they're a
 * guardian of, and the unit's public feed to share. Each event's title starts with the feed owner's RSVP status.
 */
@Component({
  selector: 'app-calendar-feed',
  imports: [NgTemplateOutlet],
  template: `
  <button type="button" class="btn secondary" (click)="open(dlg)">Add to my calendar</button>
  <dialog #dlg class="card" style="max-width:620px;width:95vw;padding:1rem">
    <h2 style="margin-top:0">Add to my calendar</h2>
    @if (err()) { <div class="error">{{ err() }}</div> }
    @if (feeds().length) {
      <p class="small">Your own calendar of this unit's events{{ hasScouts() ? ': the ones for you and your youth members' : '' }}. Each event starts with
        your RSVP, like <strong>[Yes]</strong> or <strong>[No response]</strong>{{ hasScouts() ? ", and its details list your family's responses" : ', and its details list your response' }}
        and event positions. It updates on its own (most calendar apps check every few hours). The address is yours alone, so don't share it.</p>
      <ng-container *ngTemplateOutlet="feedLinks; context: { $implicit: feeds()[0] }" />

      @if (feeds().length > 1) {
        <h3>Your youth members' calendars</h3>
        <p class="small muted">Their own calendar, for their phone or yours: the events for them, starting with their RSVP.</p>
        @for (f of feeds().slice(1); track f.userId) {
          <h4 style="margin:.8rem 0 .3rem">{{ f.name }}</h4>
          <ng-container *ngTemplateOutlet="feedLinks; context: { $implicit: f }" />
        }
      }

      <p class="small muted">Other apps: paste the address where they ask for a calendar from the web, a subscription or an internet calendar (.ics).</p>
      <h3>Public events</h3>
      <p class="small muted">Anyone can use this one: it has only the events marked public.</p>
      <div class="row" style="align-items:center;gap:.4rem">
        <input readonly [value]="publicFeed" (focus)="$any($event.target).select()" aria-label="Public calendar feed address" style="flex:1 1 auto">
        <button type="button" class="small secondary" (click)="copy(publicFeed)">{{ copied() === publicFeed ? 'Copied' : 'Copy' }}</button>
      </div>
    } @else if (!err()) { <p class="muted">Loading…</p> }
    <div class="actions" style="margin-top:.6rem"><button type="button" class="secondary" (click)="dlg.close()">Close</button></div>
  </dialog>

  <ng-template #feedLinks let-f>
    <div class="row" style="align-items:center;gap:.4rem">
      <input readonly [value]="f.url" (focus)="$any($event.target).select()" [attr.aria-label]="f.name + ' calendar feed address'" style="flex:1 1 auto">
      <button type="button" class="small" (click)="copy(f.url)">{{ copied() === f.url ? 'Copied' : 'Copy' }}</button>
    </div>
    <div class="actions" style="margin-top:.6rem;flex-wrap:wrap">
      <a class="btn small" [href]="webcal(f.url)" (click)="restamp($event, webcal(stamped(f.url)))"
        title="On an iPhone, iPad or Mac: opens Calendar to subscribe, and the calendar goes in your iCloud account so it's on all your Apple devices">Apple Calendar (iPhone, iPad, Mac)</a>
      <a class="btn small secondary" [href]="webcal(f.url)" (click)="restamp($event, webcal(stamped(f.url)))">Outlook desktop and other apps</a>
      <a class="btn small secondary" [href]="google(f.url)" (click)="restamp($event, google(stamped(f.url)))" target="_blank" rel="noopener">Google Calendar</a>
      <a class="btn small secondary" [href]="outlook(f, 'outlook.live.com')" (click)="restamp($event, outlook(f, 'outlook.live.com', stamped(f.url)))" target="_blank" rel="noopener">Outlook.com</a>
      <a class="btn small secondary" [href]="outlook(f, 'outlook.office.com')" (click)="restamp($event, outlook(f, 'outlook.office.com', stamped(f.url)))" target="_blank" rel="noopener">Outlook (work or school)</a>
    </div>
    <p class="small muted" style="margin:.4rem 0 0">Shared this address by mistake?
      <a href="" (click)="$event.preventDefault(); reset(f)">Get a new address</a> (calendars using the old one stop updating).</p>
  </ng-template>`,
})
export class CalendarFeed {
  private api = inject(Api);
  private auth = inject(Auth);
  private units = inject(UnitService);
  private branding = inject(BrandingService);
  feeds = signal<Feed[]>([]);
  err = signal('');
  copied = signal('');
  hasScouts = () => this.feeds().length > 1;
  /** The unit's public feed (the unit by ?org= on a multi-unit site). */
  publicFeed = `${location.origin}/api/calendar/public.ics` + (this.units.multi && this.units.unit() ? `?org=${encodeURIComponent(this.units.unit()!.slug)}` : '');

  async open(dlg: HTMLDialogElement) {
    dlg.showModal();
    if (this.feeds().length) return;
    this.err.set('');
    try {
      const me = this.auth.me();
      const mine = await this.api.get<{ token: string }>('/api/calendar/token');
      const list: Feed[] = [{ userId: null, name: me?.displayName ?? 'You', url: this.address(mine.token) }];
      for (const s of me?.scouts ?? []) {
        const t = await this.api.get<{ token: string }>('/api/calendar/token', { userId: s.id });
        list.push({ userId: s.id, name: s.displayName, url: this.address(t.token) });
      }
      this.feeds.set(list);
    } catch (e) { this.err.set(errorText(e)); }
  }

  async reset(f: Feed) {
    const whose = f.userId ? `${f.name}'s` : 'your';
    if (!confirm(`Get a new address for ${whose} calendar? Calendars subscribed to the old one stop updating until they subscribe again.`)) return;
    try {
      const t = await this.api.post<{ token: string }>('/api/calendar/token/reset' + (f.userId ? `?userId=${f.userId}` : ''));
      this.feeds.set(this.feeds().map(x => x.userId === f.userId ? { ...x, url: this.address(t.token) } : x));
    } catch (e) { this.err.set(errorText(e)); }
  }

  private address = (token: string) => `${location.origin}/api/calendar/feed/${token}.ics`;
  webcal = (url: string) => url.replace(/^https?:/, 'webcal:');
  google = (url: string) => `https://calendar.google.com/calendar/render?cid=${encodeURIComponent(this.webcal(url))}`;
  outlook = (f: Feed, host: string, url = f.url) => {
    const name = this.branding.shown().siteName + (f.userId ? `: ${f.name}` : '');
    return `https://${host}/calendar/0/addfromweb?url=${encodeURIComponent(url)}&name=${encodeURIComponent(name)}`;
  };

  /**
   * The feed address with the current date and time added (?added=20261208T153012Z; the server ignores it), so each
   * subscription is a new, separate calendar: calendar apps treat an address they already have as the same calendar.
   */
  stamped(url: string) {
    const added = new Date().toISOString().replace(/[-:]|\.\d+/g, '');
    return url + (url.includes('?') ? '&' : '?') + 'added=' + added;
  }

  /** On click, points the link at a freshly stamped address before the browser follows it. */
  restamp(e: Event, href: string) { (e.currentTarget as HTMLAnchorElement).href = href; }

  /** Copies the address, stamped at the moment it's copied; the Copied label is keyed to the address shown. */
  async copy(url: string) {
    try { await navigator.clipboard.writeText(this.stamped(url)); this.copied.set(url); setTimeout(() => this.copied.set(''), 2000); }
    catch { this.err.set('Copy the address by selecting it.'); }
  }
}
