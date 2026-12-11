import { Component, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { Api } from '../core/api';
import { Subscription } from 'rxjs';
import { Auth } from '../core/auth';
import { Messaging } from '../core/messaging';
import { BrandingService } from '../core/branding';
import { rsvpLabels } from '../core/enums';
import { MarkdownView, inlineDocIds } from '../shared/markdown';
import { Attachments } from '../shared/attachments';
import { FocusImage } from '../shared/focus-image';
import { CardLink } from '../shared/card-link';
import { PageContent } from './page-view';
import { UnitService } from '../core/unit';
import { isScheduled, scheduleLabel } from '../core/schedule';

/**
 * The home page: pages without an address (home page content) first, then upcoming events and recent posts. A section
 * with nothing in it is left out, and the other one takes the full width.
 */
@Component({
  imports: [RouterLink, DatePipe, MarkdownView, Attachments, FocusImage, CardLink, PageContent],
  template: `
  @if (auth.loggedIn() && auth.approved()) {
    <h1>Welcome{{ auth.me() ? ', ' + auth.me()!.displayName : '' }}</h1>
    @for (r of requests(); track r.id) {
      <div class="warn between">
        <span><strong>{{ r.requestedBy || r.name }}</strong> asked to list you as {{ r.type === 1 ? 'a guardian of' : 'an emergency contact for' }} <strong>{{ r.name }}</strong>.
          @if (r.type === 1) { <span class="small">Guardians can RSVP for the youth member and open their health form.</span> }</span>
        <span class="actions"><button class="small" (click)="answer(r, true)">Confirm</button><button class="small secondary" (click)="answer(r, false)">Decline</button></span>
      </div>
    }
    @if (pending().length) {
      <div class="warn">
        <strong>RSVPs waiting for your confirmation:</strong>
        @for (p of pending(); track $index) { <div><a [routerLink]="['/events', p.eventId]">{{ p.name }}: {{ p.title }}</a></div> }
      </div>
    }
    @for (pg of homePages(); track pg.id) { <section class="card"><app-page-content [page]="pg" [showTitle]="false" /></section> }
    <div [class.two-col]="events().length > 0 && posts().length > 0">
      @if (events().length) {
      <section class="card">
        <div class="between"><h2>Upcoming events</h2><a routerLink="/events">All events</a></div>
        @for (e of events().slice(0, 6); track e.id) {
          <div class="focus-wrap dash-item" [cardLink]="['/events', e.id]" [class.draft]="e.isPublished === false" [class.scheduled]="scheduled(e)">
            @if (e.focusDocumentId) { <app-focus-image [docId]="e.focusDocumentId" [alt]="e.title" [compact]="true" [clickable]="false" /> }
            <div class="title-row"><a [routerLink]="['/events', e.id]"><strong>{{ e.title }}</strong></a>
              <span class="badges">@if (e.isPublished === false) { <span class="badge draft-badge">DRAFT</span> }
                @if (scheduled(e)) { <span class="badge scheduled-badge">{{ scheduleLabel(e) }}</span> }</span></div>
            <div class="small muted">{{ e.startDateTime | date: 'EEE MMM d, h:mm a' }}{{ e.location ? ' · ' + e.location : '' }}</div>
            <div class="badges" style="margin-top:.2rem">
              @if (forMe(e) || e.myStatus) {
                <span class="badge" [class.green]="e.myStatus === 1" [class.red]="e.myStatus === 2" [class.amber]="!e.myStatus">
                  Your response: {{ e.myStatus ? rsvp[e.myStatus] : 'none yet' }}</span>
              }
              @for (r of e.rsvps; track r.userId) {
                @if (r.userId !== auth.me()?.id) { <span class="badge" [class.green]="r.status === 1" [class.red]="r.status === 2">{{ r.displayName }}: {{ rsvp[r.status] }}</span> }
              }
              @for (p of e.positions; track $index) { <span class="badge green">{{ p.isMe ? 'You' : p.displayName }}: {{ p.title }}</span> }
            </div>
          </div>
        }
      </section>
      }
      @if (posts().length) {
      <section class="card">
        <div class="between"><h2>Recent posts</h2><a routerLink="/posts">All posts</a></div>
        @for (p of posts().slice(0, 6); track p.id) {
          <div class="focus-wrap dash-item" [cardLink]="['/posts', p.id]" [class.draft]="p.isPublished === false" [class.scheduled]="scheduled(p)">
            @if (p.focusDocumentId) { <app-focus-image [docId]="p.focusDocumentId" [alt]="p.title" [compact]="true" [clickable]="false" /> }
            <div class="title-row"><a [routerLink]="['/posts', p.id]"><strong>{{ p.title }}</strong></a>
              <span class="badges">@if (p.isPublished === false) { <span class="badge draft-badge">DRAFT</span> }
                @if (scheduled(p)) { <span class="badge scheduled-badge">{{ scheduleLabel(p) }}</span> }
                @if (!p.read && p.hasQuestions) { <span class="badge amber">Please answer</span> }
                @else if (!p.read && p.readRsvpRequired) { <span class="badge amber">Please read</span> }</span></div>
            <div class="small muted">{{ p.createdAt | date: 'mediumDate' }} · {{ p.author }}</div>
          </div>
        }
      </section>
      }
    </div>
    @if (loaded() && !events().length && !posts().length && !homePages().length) {
      <p class="muted">No upcoming events or posts yet. <a routerLink="/events">Events</a> · <a routerLink="/posts">Posts</a></p>
    }
  } @else {
    <div class="card" style="text-align:center;padding:2rem">
      @if (branding.shown().logoUrl; as logo) { <img [src]="logo" alt="" style="max-height:120px;max-width:100%"> }
      <h1>{{ branding.shown().logoUrl ? '' : '⚜ ' }}{{ branding.shown().siteName }}</h1>
      @if (units.isDefault || units.noSlug) {
        <p class="muted">Find your pack or troop to sign in and see its events and news.</p>
      } @else { <p class="muted">Events, news, messaging and records for our unit.</p> }
      @if ((units.isDefault || units.noSlug) && !auth.loggedIn()) {
        <!-- The site admins sign in at /login; it isn't advertised. -->
        <div class="actions" style="justify-content:center"><a class="btn" [href]="units.allUnitsUrl()">Find your unit</a></div>
      } @else if (auth.loggedIn()) {
        <div class="warn" style="text-align:left">Thanks for signing up, {{ auth.me()?.displayName }}. A User Manager needs to approve your account; until then
          you can see public events and posts. Meanwhile, please complete <a routerLink="/profile">your profile</a>.</div>
      } @else { <a class="btn" routerLink="/login">Sign in</a> }
    </div>
    @for (pg of homePages(); track pg.id) { <section class="card"><app-page-content [page]="pg" [showTitle]="false" /></section> }
    <div [class.two-col]="events().length > 0 && posts().length > 0">
      @if (events().length) {
      <section class="card"><h2>Events</h2>
        @for (e of events(); track e.id) {
          <div class="focus-wrap dash-item">
            @if (e.focusDocumentId) { <app-focus-image [docId]="e.focusDocumentId" [alt]="e.title" [compact]="true" [clickable]="false" /> }
            <strong>{{ e.title }}</strong>
          <div class="small muted">{{ e.startDateTime | date: 'EEE MMM d, h:mm a' }} {{ e.location ? '· ' + e.location : '' }}</div>
            @if (e.description) { <div class="small"><app-markdown [text]="e.description" /></div> }
          </div>
        }
      </section>
      }
      @if (posts().length) {
      <section class="card"><h2>News</h2>
        @for (p of posts(); track p.id) {
          <div style="margin-bottom:.8rem"><strong>{{ p.title }}</strong>
            <div class="small muted">{{ p.createdAt | date: 'mediumDate' }}</div>
            <div class="focus-wrap">
              @if (p.focusDocumentId) { <app-focus-image [docId]="p.focusDocumentId" [alt]="p.title" /> }
              <app-markdown [text]="p.description" />
            </div>
            <app-attachments [docs]="withoutFocus(p)" />
          </div>
        }
      </section>
      }
    </div>
  }`,
})
export class HomePage {
  scheduled = isScheduled; scheduleLabel = scheduleLabel;
  auth = inject(Auth);
  private api = inject(Api);
  events = signal<any[]>([]);
  posts = signal<any[]>([]);
  /** Pages without an address: shown above events and posts. */
  homePages = signal<any[]>([]);
  loaded = signal(false);
  units = inject(UnitService);
  pending = signal<any[]>([]);
  requests = signal<any[]>([]);
  private messaging = inject(Messaging);
  private sub?: Subscription;
  branding = inject(BrandingService);
  rsvp = rsvpLabels;
  /** Whether the event asks for RSVPs from your member type. */
  forMe = (e: any) => !e.rsvpUserTypes || ((e.rsvpUserTypes & (this.auth.me()?.userType ?? 0)) !== 0);
  withoutFocus = (p: any) => { const inline = inlineDocIds(p.description); return p.documents.filter((d: any) => d.id !== p.focusDocumentId && !inline.has(d.id)); };

  ngOnDestroy() { this.sub?.unsubscribe(); }

  loadRequests() { this.api.get('/api/users/relationship-requests').then(r => this.requests.set(r)).catch(() => {}); }

  async answer(r: any, accept: boolean) {
    await this.api.post(`/api/users/relationship-requests/${r.id}/${accept ? 'confirm' : 'decline'}`).catch(() => {});
    this.loadRequests();
    if (accept) this.auth.load(); // a confirmed guardian link adds a scout
  }

  async ngOnInit() {
    if (this.auth.loggedIn() && !this.auth.me()) await this.auth.load();
    if (this.auth.loggedIn() && this.auth.approved()) {
      this.loadRequests();
      this.sub = this.messaging.events$.subscribe(e => { if (e.type === 'relationship') this.loadRequests(); });
      const [events, posts, pages] = await Promise.all([this.api.get('/api/events'), this.api.get('/api/posts'), this.api.get('/api/pages/home')]);
      // Content Writers' post list includes pages (to edit them); the home page shows them separately.
      this.events.set(events); this.posts.set(posts.filter((p: any) => !p.isPage)); this.homePages.set(pages);
      const me = this.auth.me() ?? await this.auth.load();
      const scoutIds = new Set((me?.scouts ?? []).map(s => s.id));
      this.pending.set(events.flatMap((e: any) => e.rsvps.filter((r: any) => r.needsConfirmation && scoutIds.has(r.userId))
        .map((r: any) => ({ eventId: e.id, title: e.title, name: r.displayName }))));
    } else {
      const [events, posts, pages] = await Promise.all([this.api.get('/api/public/events'), this.api.get('/api/public/posts'), this.api.get('/api/pages/home')]);
      this.events.set(events); this.posts.set(posts); this.homePages.set(pages);
    }
    this.loaded.set(true);
  }
}
