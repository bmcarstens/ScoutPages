import { Component, DestroyRef, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { Api } from '../core/api';
import { Auth } from '../core/auth';
import { BrandingService } from '../core/branding';
import { UserType, rsvpLabels, rsvpOrder } from '../core/enums';
import { errorText } from '../core/api';
import { FocusImage } from '../shared/focus-image';
import { CardLink } from '../shared/card-link';
import { isHappeningNow, isScheduled, scheduleLabel } from '../core/schedule';
import { CalendarFeed } from '../shared/calendar-feed';
import { CoverageBadge } from '../shared/coverage';

@Component({
  imports: [RouterLink, DatePipe, FocusImage, CardLink, CalendarFeed, CoverageBadge],
  template: `
  <div class="between"><h1>Events</h1>
    <span class="actions"><app-calendar-feed />
      @if (auth.has(auth.roles.EventManager)) { <a class="btn" routerLink="/events/new">+ New event</a> }</span>
  </div>
  @if (err()) { <div class="error">{{ err() }}</div> }
  @if (msg()) { <div class="ok">{{ msg() }}</div> }
  <div class="tabs"><button [class.active]="!past()" (click)="load(false)">Upcoming</button><button [class.active]="past()" (click)="load(true)">Past</button></div>
  <div class="two-col cards">
    @for (e of events(); track e.id) {
      <div class="card" [cardLink]="['/events', e.id]" [class.draft]="e.isPublished === false" [class.scheduled]="scheduled(e)">
        @if (e.focusDocumentId) { <app-focus-image [docId]="e.focusDocumentId" [alt]="e.title" [compact]="true" [clickable]="false" class="card-cover" /> }
        <div class="title-row"><a [routerLink]="['/events', e.id]"><strong>{{ e.title }}</strong></a>
          <span class="badges">@if (happening(e)) { <span class="badge happening-badge" title="This event has started and hasn't ended yet">Happening now</span> }
            <app-coverage-badge [coverage]="e.coverage" />@if (e.isPublished === false) { <span class="badge draft-badge">DRAFT</span> }
            @if (scheduled(e)) { <span class="badge scheduled-badge">{{ scheduleLabel(e) }}</span> } @if (e.isPublic) { <span class="badge" title="Public: visitors who aren't signed in see it too" aria-label="Public">📢</span> }
            @if (e.canEdit && !manager()) { <span class="badge green" title="An Event Manager made you an editor of this event">You can edit</span> }
            @if (e.equipmentRequired && brand.equipmentEnabled()) { <span class="badge" title="Equipment: unit equipment is needed for this outing" aria-label="Equipment needed">⛺</span> }</span></div>
        <div class="small muted">{{ e.startDateTime | date: 'EEE MMM d, h:mm a' }} – {{ e.endDateTime | date: 'EEE MMM d, h:mm a' }}</div>
        @if (e.location) { <div class="small">{{ e.location }}</div> }
        @if (e.units.length) { <div class="small muted">For: {{ e.units.join(', ') }}</div> }
        <div class="title-row small" style="margin-top:.4rem"><span>{{ e.attending }} attending</span>
          <span class="badges">@for (p of e.positions ?? []; track $index) { <span class="badge green">{{ p.isMe ? 'You' : p.displayName }}: {{ p.title }}</span> }</span></div>
        @if (e.people?.length) {
          <div class="list-rsvp">
            @for (p of e.people; track p.userId) {
              <div class="between">
                <span class="small title-row" style="flex:1 1 auto"><strong>{{ p.isSelf ? 'You' : p.displayName }}</strong>
                  <span class="badges">@if (p.needsConfirmation && p.status !== 2) { <span class="badge amber">Awaiting guardian</span> }
                    @if (p.isLocked) { <span class="badge red">Locked</span> }</span></span>
                @if (!e.ended && (e.rsvpOpen || manager())) {
                  <span class="rsvp-buttons" role="group" [attr.aria-label]="'RSVP for ' + (p.isSelf ? 'you' : p.displayName)">
                    @for (s of choices(p); track s) {
                      <button type="button" [class.secondary]="p.status !== s" [attr.aria-pressed]="p.status === s"
                        [disabled]="busy() || (p.isLocked && !manager())" (click)="pick(e, p, s)">{{ labels[s] }}</button>
                    }
                  </span>
                } @else { <span class="small muted">{{ p.status ? labels[p.status] : 'No response' }} · {{ e.ended ? 'Event ended' : 'RSVPs closed' }}</span> }
              </div>
            }
          </div>
        }
      </div>
    } @empty { <p class="muted">No events.</p> }
  </div>`,
})
export class EventsPage {
  scheduled = isScheduled; scheduleLabel = scheduleLabel;
  /** The time "Happening now" is judged by: updated every minute, so the badge comes and goes while the page is open. */
  private now = signal(Date.now());
  happening = (e: any) => isHappeningNow(e, this.now());
  constructor() {
    const tick = setInterval(() => this.now.set(Date.now()), 60_000);
    inject(DestroyRef).onDestroy(() => clearInterval(tick));
  }
  auth = inject(Auth);
  brand = inject(BrandingService);
  private api = inject(Api);
  events = signal<any[]>([]);
  past = signal(false);
  labels = rsvpLabels;
  ngOnInit() { this.load(false); }
  async load(past: boolean) { this.past.set(past); this.events.set(await this.api.get('/api/events', { past })); }

  private router = inject(Router);
  busy = signal(false); err = signal(''); msg = signal('');
  manager = () => this.auth.has(this.auth.roles.EventManager);
  /** Same choices as the event page: a scout answering for themselves isn't offered Yes. */
  choices = (p: any) => p.userType === UserType.Scout && p.isSelf && !this.manager() ? rsvpOrder.filter(s => s !== 1) : rsvpOrder;

  /**
   * Changes only the status (answers already given are kept). Saying Yes to an event with required questions
   * nobody has answered yet opens the event page to answer them.
   */
  async pick(e: any, p: any, s: number) {
    this.err.set(''); this.msg.set('');
    // The event asks questions: answer them on the event page before anything is saved ("No" needs no answers).
    if (s !== 2 && e.hasQuestions) {
      this.router.navigate(['/events', e.id], { queryParams: { rsvpFor: p.userId, status: s } });
      return;
    }
    this.busy.set(true);
    try {
      await this.api.put(`/api/events/${e.id}/rsvp/${p.userId}/status`, { status: s });
      this.msg.set(`${p.isSelf ? 'You' : p.displayName}: ${this.labels[s]} for ${e.title}.`);
      await this.load(this.past());
    } catch (x) {
      // Usually a required question still needs an answer: finish on the event page.
      if (s === 1 && e.hasRequiredQuestions) this.router.navigate(['/events', e.id], { queryParams: { rsvpFor: p.userId, status: s } });
      else this.err.set(errorText(x));
    } finally { this.busy.set(false); }
  }
}
