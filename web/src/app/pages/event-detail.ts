import { Component, inject, input, signal, viewChild } from '@angular/core';
import { CurrencyPipe, DatePipe, Location, NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';
import { Api, errorText } from '../core/api';
import { Auth } from '../core/auth';
import { LookupService } from '../core/lookups';
import { acceptDocuments, acceptImages } from '../core/files';
import { MarkdownEditor, MarkdownView, inlineDocIds } from '../shared/markdown';
import { Attachments } from '../shared/attachments';
import { PhotoTile } from '../shared/photo-tile';
import { FocusImage } from '../shared/focus-image';
import { CheckinDialog } from '../shared/checkin-dialog';
import { CheckoutDialog } from '../shared/checkout-dialog';
import { QuestionForm, answersToSend, missingRequired } from '../shared/question-form';
import { BrandingService } from '../core/branding';
import { conditionLabels, flagLabels, isRegisteredLeader, rsvpLabels, rsvpOrder, userTypeLabels, UserType } from '../core/enums';
import { isScheduled, scheduleLabel } from '../core/schedule';
import { EventQr } from '../shared/event-qr';
import { KioskLinkDialog } from '../shared/kiosk-link-dialog';
import { DocThumb } from '../shared/doc-thumb';

@Component({
  imports: [RouterLink, DatePipe, CurrencyPipe, NgTemplateOutlet, FormsModule, MarkdownView, MarkdownEditor, Attachments, PhotoTile, FocusImage, CheckinDialog, CheckoutDialog, QuestionForm, EventQr, KioskLinkDialog, DocThumb],
  template: `
  @if (ev(); as e) {
    @if (e.isPublished === false) { <div class="warn">Draft: only Content Writers, Event Managers and the event's editors can see this event. Publish it from Edit.</div> }
    @if (scheduled(e)) { <div class="warn scheduled-note">Published, but not visible to members yet ({{ scheduleLabel(e) }}). Only Content Writers and Event Managers can see it now.</div> }
    <div class="between">
      <h1>{{ e.title }}</h1>
      <div class="actions">
        @if (e.permissions.edit) { <a class="btn secondary small" [routerLink]="['/events', e.id, 'edit']">Edit</a> }
        @if (e.permissions.manage) { <a class="btn secondary small" [routerLink]="['/events', e.id, 'manage']">RSVPs & positions</a> }
        @if (e.permissions.manage) { <button class="secondary small" [disabled]="copying()" (click)="copy(e)"
          title="Start a draft of a new event one week later at the same time, with the same details, attachments and editors">Copy</button> }
        @if (e.permissions.roster) { <a class="btn secondary small" [routerLink]="['/events', e.id, 'roster']">Roster</a> }
        @if (e.canTakeAttendance) { <a class="btn secondary small" [routerLink]="['/events', e.id, 'attendance']">Attendance ({{ e.attendedCount }})</a>
          <app-kiosk-link [eventId]="e.id" [title]="e.title" /> }
        <app-event-qr [eventId]="e.id" [title]="e.title" [checkIn]="e.selfCheckIn" />
      </div>
    </div>
    @if (msg()) { <div class="ok">{{ msg() }}</div> }
    @if (err()) { <div class="error">{{ err() }}</div> }
    @if (e.selfCheckIn) {
      <div class="card checkin-card" [class.highlight]="checkin() && !e.myCheckIn">
        @if (e.myCheckIn) {
          <div class="between"><span>✓ You're checked in ({{ e.myCheckIn | date: 'h:mm a' }}).</span>
            <span class="actions">@if (e.selfCheckInOpen) { <button class="small secondary" [disabled]="checkingIn()" (click)="checkIn(false)">Undo</button> }
              @if (e.selfCheckInOpen || e.canTakeAttendance) { <ng-container *ngTemplateOutlet="station" /> }</span></div>
        } @else if (e.selfCheckInOpen) {
          <div class="between"><span><strong>At the event?</strong> Let the leaders know you're here.</span>
            <span class="actions"><button [disabled]="checkingIn()" (click)="checkIn(true)">I'm here – check in</button>
              <ng-container *ngTemplateOutlet="station" /></span></div>
        } @else {
          <div class="between"><span class="small muted">Check-in opens 2 hours before the event starts and closes 6 hours after it ends.</span>
            @if (e.canTakeAttendance) { <ng-container *ngTemplateOutlet="station" /> }</div>
        }
        <!-- A check-in station: a shared screen (tablet, laptop) at the sign-in table where people type their name. -->
        <ng-template #station>
          <button type="button" class="small secondary" (click)="openStation(e.id)"
            title="Opens a full-screen window where people type their name to check in, for a tablet or laptop at the sign-in table">Check-in station ⛶</button>
        </ng-template>
      </div>
    }
    <div class="event-main" [class.with-map]="!!e.location">
    <div class="event-left">
    @if (e.description || e.focusDocumentId) {
      <div class="card focus-wrap">
        @if (e.focusDocumentId) { <app-focus-image [docId]="e.focusDocumentId" [alt]="e.title" /> }
        @if (e.description) { <app-markdown [text]="e.description" /> }
      </div>
    }
    <div class="grid">
      <div class="card">
        <div><strong>When:</strong> {{ e.startDateTime | date: 'EEE MMM d, y, h:mm a' }} – {{ e.endDateTime | date: 'EEE MMM d, h:mm a' }}</div>
        @if (e.location) {
          <div><strong>Where:</strong> <a [href]="mapUrl(e.location)" target="_blank" rel="noopener noreferrer">{{ e.location }}</a></div>
          <div class="small" style="margin:.1rem 0 .3rem">
            <a [href]="appleMaps(e.location)" target="_blank" rel="noopener noreferrer">Apple Maps</a> ·
            <a [href]="googleMaps(e.location)" target="_blank" rel="noopener noreferrer">Google Maps</a> ·
            <a href="" (click)="$event.preventDefault(); copyLocation(e.location)">{{ copied() ? 'Copied' : 'Copy' }}</a>
          </div>
        }
        <div><strong>RSVP by:</strong> {{ e.rsvpDeadline | date: 'EEE MMM d, h:mm a' }}</div>
        <div><strong>RSVPs from:</strong> {{ flags(e.rsvpUserTypes) }}</div>
        @if (e.units.length) { <div><strong>For:</strong> {{ unitNames(e) }}</div> }
        @if (e.minAge) { <div><strong>Minimum age:</strong> {{ e.minAge }}</div> }
        @if (e.minRank) { <div><strong>Minimum rank:</strong> {{ e.minRank }}</div> }
        @if (e.swimClassification) { <div><strong>Swim classification:</strong> {{ e.swimClassification }}</div> }
        @if (e.equipmentRequired && brand.equipmentEnabled()) { <div><strong>Equipment:</strong> unit equipment is needed for this outing</div> }
        @if (e.driversNeeded) { <div><strong>Drivers:</strong> needed ({{ e.driversConfirmed }} {{ e.driversConfirmed === 1 ? 'leader is' : 'leaders are' }} driving so far)</div> }
        @if (e.myPositions.length) { <div><strong>Your positions:</strong> {{ e.myPositions.join(', ') }}</div> }
      </div>
      <div class="card">
        <h2 style="margin-top:0">Cost</h2>
        @for (c of e.costs; track c.id) {
          <div>{{ c.label }}: {{ c.amount | currency }} {{ c.appliesUntil ? '(RSVP by ' + (c.appliesUntil | date: 'MMM d') + ')' : '' }}
            {{ c.appliesToUserTypes ? '· ' + flags(c.appliesToUserTypes) : '' }}</div>
        } @empty { <div class="muted">Free</div> }
        @if (withoutFocus(e).length) {
          <h2>Documents</h2>
          <app-attachments [docs]="withoutFocus(e)" />
        }
        @if (e.assignments.length) {
          <h2>Event positions</h2>
          @for (a of e.assignments; track a.id) { <div>{{ a.title }}: {{ a.displayName }}</div> }
        }
      </div>
    </div>
    </div>
    @if (e.location) {
      <div class="card map-card">
        <iframe [src]="mapEmbed(e.location)" [title]="'Map of ' + e.location" loading="lazy" referrerpolicy="no-referrer-when-downgrade" allowfullscreen></iframe>
        <a class="small" [href]="googleMaps(e.location)" target="_blank" rel="noopener noreferrer">Open in Google Maps</a>
      </div>
    }
    </div>

    @if (e.ended) { <h2>RSVP</h2><p class="muted">This event has ended, so RSVPs are closed.</p> } @else {
    <h2>{{ rsvpForms().length > 1 ? 'RSVP for you and your youth' : 'RSVP' }}</h2>
    @if (!rsvpForms().length) { <p class="muted">This event asks for RSVPs from {{ who(e.rsvpUserTypes) }} only.</p> }
    @for (p of rsvpForms(); track p.userId) {
      <div class="card">
        <div class="between">
          <span class="rsvp-who" style="flex:1 1 auto">
            <a href="" class="rsvp-toggle" [attr.aria-expanded]="isOpen(p)" (click)="$event.preventDefault(); toggleOpen(p)">{{ isOpen(p) ? '▾' : '▸' }}</a>
            <strong>{{ p.displayName }}</strong> <span class="muted small">({{ p.isSelf ? 'you' : types[p.userType] }})</span>
            @if (p.rsvp) {
              <span class="badges">
                @if (p.rsvp.isLocked) { <span class="badge red">Locked</span> }
                @if (p.rsvp.requiresGuardianConfirmation && p.rsvp.status !== 2) {
                  @if (p.rsvp.guardianConfirmedAt) { <span class="badge green">Guardian confirmed</span> }
                  @else { <span class="badge amber">Awaiting guardian</span> }
                }
                @if (p.cost) { <span class="badge">Total {{ p.cost | currency }}</span> }
              </span>
            } @else { <span class="muted small">No response yet</span> }
          </span>
          <span class="rsvp-buttons" role="group" [attr.aria-label]="'RSVP for ' + p.displayName">
            @for (s of choices(p); track s) {
              <button type="button" [class.secondary]="shownStatus(p) !== s" [attr.aria-pressed]="shownStatus(p) === s"
                [disabled]="busy() || !canPick(p, s)" [title]="pickTitle(p, s)" (click)="pick(p, s)">{{ rsvp[s] }}</button>
            }
          </span>
        </div>
        @for (w of p.warnings; track w) { <div class="warn small">{{ w }}</div> }
        @if (!p.eligible) { @for (x of p.errors; track x) { <div class="error small">{{ x }}</div> } }
        @if (p.userType === UT.Scout && p.isSelf && p.rsvp?.status !== 1) {
          <div class="small muted">Choose <strong>Want to</strong> and a guardian will mark you as going.</div>
        }
        @if (p.userType === UT.Scout && !p.isSelf && (p.rsvp?.status === 3 || p.rsvp?.status === 4)) {
          <div class="warn small">{{ p.displayName }} {{ p.rsvp.status === 3 ? 'wants to go' : 'is interested' }}. Choose <strong>Yes</strong> to sign them up, or <strong>No</strong>.</div>
        }
        @if (p.rsvp && !p.isSelf && p.rsvp.status === 1 && p.rsvp.requiresGuardianConfirmation && !p.rsvp.guardianConfirmedAt) {
          <button class="small" (click)="confirm(p)">Confirm {{ p.displayName }}'s RSVP</button>
        }
        @if (!isOpen(p)) {}
        @else if (p.rsvp?.isLocked && !e.permissions.manage) { <p class="muted small">This RSVP is locked by an Event Manager.</p> }
        @else {
          @if (p.form.status && p.form.status !== p.rsvp?.status) {
            <div class="warn small" style="margin-top:.4rem">Not saved yet: answer the questions below, then choose <strong>Save RSVP</strong>.</div>
          }
          <div class="small muted" style="margin-top:.4rem">Answering for: <strong>{{ rsvp[p.form.status] || 'choose Yes, Want to or No above' }}</strong></div>
          @if (e.driversNeeded && isLeader(p.userType) && p.form.status === 1) {
            <div class="row">
              <label class="check"><input type="checkbox" [name]="'d' + p.userId" [(ngModel)]="p.form.availableToDrive">Available to drive</label>
              @if (p.form.availableToDrive) { <label>Vehicle seats (excluding driver) <input type="number" min="0" [name]="'vs' + p.userId" [(ngModel)]="p.form.vehicleSeats"></label> }
            </div>
          }
          @if (p.userType === UT.RegisteredLeader && p.form.status === 2) {
            <label class="check"><input type="checkbox" [name]="'ca' + p.userId" [(ngModel)]="p.form.contactIfAssistanceRequired">Contact me if assistance is required</label>
          }
          @if (p.form.status !== 2) {
            <app-question-form [questions]="e.questions" [answers]="p.form.answers" [showCosts]="true" [key]="p.userId" [userType]="p.userType" />
            @if (p.contactOptions.length) {
            <label>Emergency contact for this event
              <select [name]="'ec' + p.userId" [(ngModel)]="p.form.emergencyContactUserId">
                @for (o of p.contactOptions; track o.userId) { <option [ngValue]="o.userId">{{ o.displayName }} ({{ o.relation }}{{ o.phone ? ', ' + o.phone : '' }})</option> }
              </select>
            </label>
            } @else {
              <p class="small warn">{{ p.isSelf ? 'You have' : p.displayName + ' has' }} no guardians or emergency contacts on file.
                <a [routerLink]="p.isSelf ? '/profile' : ['/members', p.userId]">Add an emergency contact</a>.</p>
            }
            <label>Related documents (permission slips, forms)
              <input type="file" [accept]="acceptDocs" (change)="attach(p, $any($event.target).files[0]); $any($event.target).value = ''">
            </label>
            @if (p.form.documents.length) {
              <div class="badges" style="margin-bottom:.5rem">@for (d of p.form.documents; track d.documentId) {
                <span class="badge" style="display:inline-flex;align-items:center;gap:.3rem"><app-doc-thumb [docId]="d.documentId" [contentType]="d.contentType" [size]="20" />{{ d.title || d.fileName }} <a href="" (click)="$event.preventDefault(); removeDoc(p, d.documentId)">×</a></span>
              }</div>
            }
          }
          <label>Notes <input [name]="'n' + p.userId" [(ngModel)]="p.form.notes"></label>
          <button (click)="save(p)" [disabled]="!p.form.status || busy()">Save RSVP{{ p.form.status ? ': ' + rsvp[p.form.status] : '' }}</button>
          @if (p.historyCount > 1) { <a href="" class="small" style="margin-left:1rem" (click)="$event.preventDefault(); showHistory(p)">History ({{ p.historyCount }})</a> }
          @if (history()[p.userId]; as h) {
            <div class="table-wrap" style="margin-top:.5rem"><table><tr><th>When</th><th>Response</th><th>By</th></tr>
              @for (x of h; track x.rsvp.id) { <tr><td>{{ x.rsvp.createdAt | date: 'short' }}</td><td>{{ rsvp[x.rsvp.status] }} {{ x.isCurrent ? '(current)' : '' }}</td><td>{{ x.submittedBy }}</td></tr> }
            </table></div>
          }
        }
      </div>
    }
    }

    @if (e.attendees.length) {
      <h2>Attending ({{ e.attendees.length }})</h2>
      <div class="grid">
        @for (g of attendeeGroups(e); track g.unit) {
          <div class="card">
            <h3 style="margin:0 0 .4rem">@if (unitIcon(g.unit); as icon) { <img class="patch lg" [src]="icon" alt=""> }{{ g.unit }} <span class="muted small">({{ g.people.length }})</span></h3>
            @for (a of g.people; track a.userId) {
              <div class="title-row"><a [routerLink]="['/people', a.userId]">{{ a.displayName }}</a>
                @if (a.userType !== UT.Scout && g.unit !== 'Adults') { <span class="muted small">({{ types[a.userType] }})</span> }
                <span class="badges">@for (p of a.positions; track p.id) {
                  <span class="badge green">{{ p.title }} @if (e.permissions.manage) { <a href="" title="Remove this position" (click)="$event.preventDefault(); unassign(p.id)">×</a> }</span>
                }</span>
              </div>
            }
          </div>
        }
      </div>
    }

    @if (e.equipment.length) {
      <h2>Equipment</h2>
      @if (e.equipment.length > 5) {
        <input type="search" placeholder="Search equipment by name or tag" [ngModel]="gearQuery()" (ngModelChange)="gearQuery.set($event)" style="margin-bottom:.5rem">
      }
      <div class="table-wrap"><table>
        <tr><th>Item</th><th>Tag</th><th>Condition</th><th>Status</th><th></th></tr>
        @for (q of gear(e); track q.id) {
          <tr><td>{{ q.title }}</td><td>{{ q.assetTag }}</td><td>{{ cond[q.condition] }}</td>
            <td>{{ q.checkedOutTo ? 'Out: ' + q.checkedOutTo.displayName : 'Available' }}</td>
            <td>
              @if (!q.checkedOutTo) {
                <button class="small" (click)="checkout(q)">Check out</button>
              } @else if (q.checkedOutTo.userId === auth.me()?.id || e.permissions.quartermaster) {
                <button class="small secondary" (click)="checkinDlg.open(q.checkedOutTo.id, q.title, q.condition)">Check in</button>
              }
            </td></tr>
        } @empty { <tr><td colspan="5" class="muted">No equipment matches.</td></tr> }
      </table></div>
    }

    <h2>Event messages</h2>
    @if (e.permissions.postMessage) {
      <div class="card">
        <app-markdown-editor name="newMsg" [(value)]="newMsg" [rows]="3" minHeight="80px" placeholder="Message to everyone following this event" />
        <div class="row" style="align-items:center">
          <label class="check"><input type="checkbox" [(ngModel)]="expires">Hide after 24 hours</label>
          <input type="file" [accept]="acceptImgs" multiple (change)="msgPhotos = $any($event.target).files">
          <button (click)="postMessage()" style="flex:0 0 auto">Post</button>
        </div>
      </div>
    }
    @for (m of messages(); track m.id) {
      <div class="card">
        <div class="small muted">{{ m.displayName }} · {{ m.postedAt | date: 'short' }} @if (m.expires) { · hides {{ m.expiresAt | date: 'short' }} }</div>
        <app-markdown [text]="m.message" />
        <div style="display:flex;flex-wrap:wrap;gap:.3rem;margin-top:.3rem">@for (ph of m.photos; track ph) { @if (photoUrls()[ph]) { <app-photo [docId]="ph" [src]="photoUrls()[ph]" maxHeight="240px" /> } }</div>
      </div>
    } @empty { <p class="muted">No messages.</p> }
    <app-checkin-dialog #checkinDlg (done)="load()" />
    <app-checkout-dialog (done)="load()" />
  } @else { <p class="muted">Loading…</p> }`,
  styles: `
    /* With a location: the details on the left, its map on the right (below them on narrow screens). */
    .event-main.with-map { display: grid; grid-template-columns: minmax(0, 1fr) minmax(280px, 38%); gap: 1rem; align-items: start; }
    @media (max-width: 800px) { .event-main.with-map { grid-template-columns: 1fr; } }
    .map-card { padding: .5rem; display: flex; flex-direction: column; gap: .3rem; position: sticky; top: 1rem; }
    .map-card iframe { width: 100%; aspect-ratio: 4 / 3; min-height: 260px; border: 0; border-radius: 6px; }
  `,
})
export class EventDetailPage {
  scheduled = isScheduled; scheduleLabel = scheduleLabel;
  private sanitizer = inject(DomSanitizer);
  api = inject(Api);
  auth = inject(Auth);
  lookups = inject(LookupService);
  id = input.required<string>();
  /** Query parameters from the Events list's RSVP buttons: whose form to open, with which answer. */
  rsvpFor = input<string>();
  status = input<string>();
  /** ?checkin=1, from the event's QR code: the check-in is highlighted. */
  checkin = input<string>();
  checkingIn = signal(false);
  ev = signal<any>(null);
  forms = signal<any[]>([]);
  /** Only the people the event asks for (by member type) get RSVP buttons. */
  rsvpForms = () => this.forms().filter(p => p.forThisEvent !== false);
  who = (t: number) => flagLabels(t, userTypeLabels).replace(/, ([^,]*)$/, ' and $1');
  messages = signal<any[]>([]);
  photoUrls = signal<Record<number, string>>({});
  acceptDocs = acceptDocuments; acceptImgs = acceptImages;
  /** Directions: Apple Maps on Apple devices, Google Maps elsewhere. */
  appleMaps = (where: string) => `https://maps.apple.com/?q=${encodeURIComponent(where)}`;
  /** The location on an embedded Google map (no API key needed), kept per address so the frame isn't reloaded on every check. */
  private embeds = new Map<string, SafeResourceUrl>();
  mapEmbed(where: string) {
    let url = this.embeds.get(where);
    if (!url) {
      url = this.sanitizer.bypassSecurityTrustResourceUrl(`https://maps.google.com/maps?q=${encodeURIComponent(where)}&output=embed`);
      this.embeds.set(where, url);
    }
    return url;
  }
  googleMaps = (where: string) => `https://www.google.com/maps/search/?api=1&query=${encodeURIComponent(where)}`;
  mapUrl = (where: string) => /iPhone|iPad|iPod|Macintosh/.test(navigator.userAgent) ? this.appleMaps(where) : this.googleMaps(where);
  copied = signal(false);
  async copyLocation(where: string) {
    try { await navigator.clipboard.writeText(where); } catch {
      const t = document.createElement('textarea'); t.value = where; document.body.appendChild(t); t.select(); document.execCommand('copy'); t.remove();
    }
    this.copied.set(true); setTimeout(() => this.copied.set(false), 2000);
  }
  withoutFocus = (e: any) => { const inline = inlineDocIds(e.description); return e.documents.filter((d: any) => d.id !== e.focusDocumentId && !inline.has(d.id)); };
  history = signal<Record<number, any[]>>({});
  msg = signal(''); err = signal('');
  newMsg = ''; expires = false; msgPhotos?: FileList;
  private checkoutDlg = viewChild.required(CheckoutDialog);
  brand = inject(BrandingService);
  rsvp = rsvpLabels; types = userTypeLabels; cond = conditionLabels; UT = UserType; isLeader = isRegisteredLeader;
  flags = (v: number) => flagLabels(v, userTypeLabels);
  unitNames = (e: any) => e.units.map((u: any) => u.name).join(', ');

  private router = inject(Router);
  private location = inject(Location);
  /**
   * Opens the check-in station in its own window, as large as the screen (browsers only go truly full screen after a
   * tap in that window, so the station offers a Full screen button). Falls back to this tab if pop-ups are blocked.
   */
  openStation(id: number) {
    const url = this.location.prepareExternalUrl(this.router.serializeUrl(this.router.createUrlTree(['/events', id, 'checkin'])));
    const w = screen.availWidth, h = screen.availHeight;
    const win = window.open(url, `checkin-${id}`, `popup,left=0,top=0,width=${w},height=${h}`);
    if (win) win.focus(); else this.router.navigate(['/events', id, 'checkin']);
  }

  copying = signal(false);
  /** Event Manager: starts a draft copy one week later (same time, details, attachments and editors) and opens it to edit. */
  async copy(e: any) {
    this.copying.set(true); this.err.set('');
    try {
      const r = await this.api.post<any>(`/api/events/${e.id}/copy`);
      this.router.navigate(['/events', r.id, 'edit']);
    } catch (err) { this.err.set(errorText(err)); }
    finally { this.copying.set(false); }
  }

  /** Checks you in (or undoes it) while the event's self check-in is open. */
  async checkIn(present: boolean) {
    const e = this.ev();
    this.checkingIn.set(true); this.err.set('');
    try {
      const r = await this.api.put<any>(`/api/events/${e.id}/attendance/${this.auth.me()!.id}`, { present });
      this.ev.set({ ...e, myCheckIn: r.checkedInAt ?? null, attendedCount: e.attendedCount + (present ? 1 : -1) });
      this.msg.set(present ? "You're checked in." : 'Check-in undone.');
    } catch (err) { this.err.set(errorText(err)); }
    this.checkingIn.set(false);
  }

  async ngOnInit() {
    this.lookups.loadDirectory(); this.lookups.load();
    await this.load();
    const p = this.forms().find(f => String(f.userId) === this.rsvpFor());
    if (p && this.status() && this.canPick(p, +this.status()!)) this.pick(p, +this.status()!);
  }
  unitIcon = (name: string) => this.lookups.data().units.find(u => u.name === name)?.iconUrl ?? null;

  async load() {
    const e = await this.api.get(`/api/events/${this.id()}`);
    this.ev.set(e);
    this.forms.set(e.people.map((p: any) => {
      const answers: Record<number, any> = {};
      for (const q of e.questions) {
        const a = p.rsvp?.answers.find((x: any) => x.questionId === q.id);
        answers[q.id] = { questionId: q.id, boolValue: a?.boolValue ?? null, optionIds: [...(a?.optionIds ?? [])] };
      }
      const r = p.rsvp;
      return { ...p, form: {
        status: r?.status ?? null, availableToDrive: r?.availableToDrive ?? false, vehicleSeats: r?.vehicleSeats ?? null,
        contactIfAssistanceRequired: r?.contactIfAssistanceRequired ?? false, notes: r?.notes ?? '',
        // A contact who is no longer a guardian/emergency contact falls back to the default.
        // Otherwise their primary emergency contact, else the first in the list.
        emergencyContactUserId: p.contactOptions.some((o: any) => o.userId === r?.emergencyContactUserId) ? r.emergencyContactUserId
          : p.defaultEmergencyContactUserId ?? p.contactOptions[0]?.userId ?? null,
        answers, documents: [...(r?.documents ?? [])]
      } };
    }));
    this.loadMessages();
  }

  async loadMessages() {
    const msgs = await this.api.get(`/api/events/${this.id()}/messages`);
    this.messages.set(msgs);
    for (const m of msgs) for (const ph of m.photos)
      if (!this.photoUrls()[ph]) this.api.imageUrl(ph).then(u => this.photoUrls.update(x => ({ ...x, [ph]: u })));
  }


  async attach(p: any, f?: File) {
    if (!f) return;
    try { const d = await this.api.upload('/api/documents', f, { title: f.name }); p.form.documents.push({ documentId: d.id, fileName: d.fileName, contentType: d.contentType }); this.forms.update(x => [...x]); }
    catch (e) { this.err.set(errorText(e)); }
  }
  removeDoc(p: any, id: number) { p.form.documents = p.form.documents.filter((d: any) => d.documentId !== id); this.forms.update(x => [...x]); }

  /** RSVP details start collapsed; the status buttons stay visible. */
  open = signal<Set<number>>(new Set());
  busy = signal(false);
  isOpen = (p: any) => this.open().has(p.userId);
  toggleOpen(p: any, force?: boolean) {
    this.open.update(s => { const n = new Set(s); (force ?? !n.has(p.userId)) ? n.add(p.userId) : n.delete(p.userId); return n; });
  }

  /** Scouts can't mark themselves "Yes"; a guardian (or an Event Manager) does. */
  private scoutSelf = (p: any) => p.userType === UserType.Scout && p.isSelf && !this.ev()?.permissions.manage;
  /** A scout answering for themselves isn't offered "Yes", unless they're already going (then they can change their answers). */
  choices = (p: any) => this.scoutSelf(p) && p.rsvp?.status !== 1 ? rsvpOrder.filter(s => s !== 1) : rsvpOrder;

  /** Scouts can't mark themselves "Yes"; locked RSVPs need an Event Manager; ineligible members can only say No. */
  canPick(p: any, s: number) {
    const e = this.ev();
    if (p.rsvp?.isLocked && !e?.permissions.manage) return false;
    if (s === 1 && this.scoutSelf(p) && p.rsvp?.status !== 1) return false;
    if (s !== 2 && !p.eligible && !e?.permissions.manage) return false;
    return true;
  }
  pickTitle(p: any, s: number) {
    if (s === 1 && this.scoutSelf(p)) return p.rsvp?.status === 1 ? "You're going: change your answers and save. Only a guardian can mark you as going again if you change it." : 'A guardian marks you as going';
    if (p.rsvp?.isLocked) return 'Locked by an Event Manager';
    return '';
  }

  /** Saves the choice straight away, unless "Yes" still needs required questions answered (then the details open). */
  /** The highlighted answer: the one being filled in while the form is open, otherwise the saved one. */
  shownStatus = (p: any) => this.isOpen(p) && p.form.status ? p.form.status : p.rsvp?.status;

  /**
   * "No" is saved straight away. Yes, Want to and Interested open the RSVP form (questions, emergency contact,
   * documents, notes) and are saved with the Save RSVP button at the bottom.
   */
  async pick(p: any, s: number) {
    p.form.status = s;
    if (s === 2) { await this.save(p); return; }
    this.toggleOpen(p, true);
    this.forms.update(x => [...x]);
    this.msg.set(''); this.err.set('');
  }

  async save(p: any) {
    this.msg.set(''); this.err.set('');
    const e = this.ev();
    const missing = p.form.status === 1 && missingRequired(e.questions, p.form.answers, p.userType).length > 0;
    if (missing) { this.err.set(`Answer the required questions (*) for ${p.displayName}, then choose Save RSVP.`); return; }
    this.busy.set(true);
    const f = p.form;
    const answers = answersToSend(f.answers, this.ev().questions, p.userType);
    try {
      await this.api.post(`/api/events/${this.id()}/rsvp/${p.userId}`, {
        status: f.status, availableToDrive: f.availableToDrive, vehicleSeats: f.vehicleSeats, contactIfAssistanceRequired: f.contactIfAssistanceRequired,
        emergencyContactUserId: f.emergencyContactUserId, notes: f.notes, answers, documentIds: f.documents.map((d: any) => d.documentId)
      });
      this.msg.set(`RSVP saved for ${p.displayName}: ${this.rsvp[f.status]}.`);
      await this.load();
    } catch (e) { this.err.set(errorText(e)); }
    finally { this.busy.set(false); }
  }

  async confirm(p: any) {
    try { await this.api.post(`/api/events/${this.id()}/rsvp/${p.userId}/confirm`); this.msg.set('Confirmed.'); await this.load(); }
    catch (e) { this.err.set(errorText(e)); }
  }

  async showHistory(p: any) {
    const h = await this.api.get(`/api/events/${this.id()}/rsvp/${p.userId}/history`);
    this.history.update(x => ({ ...x, [p.userId]: h }));
  }

  async postMessage() {
    this.err.set('');
    try {
      const photoIds: number[] = [];
      for (const f of Array.from(this.msgPhotos ?? [])) photoIds.push((await this.api.upload('/api/documents', f)).id);
      await this.api.post(`/api/events/${this.id()}/messages`, { message: this.newMsg, expires: this.expires, photoDocumentIds: photoIds });
      this.newMsg = ''; this.msgPhotos = undefined;
      await this.loadMessages();
    } catch (e) { this.err.set(errorText(e)); }
  }

  /** Quartermasters pick who is responsible; everyone else checks the item out to themselves. */
  async checkout(q: any) {
    const e = this.ev();
    if (e.permissions.quartermaster) {
      const people = e.attendees.filter((u: any) => u.userId !== this.auth.me()?.id).map((u: any) => ({ id: u.userId, displayName: u.displayName }));
      this.checkoutDlg().open(q.id, q.title, people, +this.id());
      return;
    }
    this.err.set('');
    try { await this.api.post('/api/equipment/checkout', { equipmentId: q.id, eventId: +this.id(), userId: null }); await this.load(); }
    catch (err) { this.err.set(errorText(err)); }
  }

  /** Event Managers remove a position from the attendee list. */
  async unassign(assignmentId: number) {
    if (!confirm('Remove this position?')) return;
    this.err.set('');
    try { await this.api.delete(`/api/events/${this.id()}/assignments/${assignmentId}`); await this.load(); }
    catch (e) { this.err.set(errorText(e)); }
  }

  gearQuery = signal('');
  gear = (e: any) => {
    const q = this.gearQuery().trim().toLowerCase();
    return q ? e.equipment.filter((x: any) => `${x.title} ${x.assetTag ?? ''}`.toLowerCase().includes(q)) : e.equipment;
  };

  /** Attendees grouped by den/patrol (adults last), as returned in display order by the API. */
  attendeeGroups(e: any) {
    const groups: { unit: string; people: any[] }[] = [];
    for (const a of e.attendees) {
      const g = groups.find(x => x.unit === a.unit);
      if (g) g.people.push(a); else groups.push({ unit: a.unit, people: [a] });
    }
    return groups;
  }
}
