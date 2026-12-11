import { Component, inject, input, signal } from '@angular/core';
import { CurrencyPipe, DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Api, errorText } from '../core/api';
import { LookupService } from '../core/lookups';
import { canHoldEventPosition, rsvpLabels, rsvpOrder, userTypeLabels } from '../core/enums';
import { CoverageBadge, CoveragePanel } from '../shared/coverage';
import { DocThumb } from '../shared/doc-thumb';

@Component({
  imports: [RouterLink, FormsModule, CurrencyPipe, DatePipe, CoverageBadge, CoveragePanel, DocThumb],
  template: `
  <a [routerLink]="['/events', id()]">← Back to event</a>
  <h1>{{ ev()?.title }}: RSVPs & positions</h1>
  @if (err()) { <div class="error">{{ err() }}</div> }
  @if (ev(); as e) {
    <div class="card">
      <h2 style="margin-top:0">Attendance check <app-coverage-badge [coverage]="e.coverage" /></h2>
      <p class="muted small" style="margin:0">From everyone answering Yes. A female youth attending needs a female registered leader, a male youth a male
        registered leader; at least two registered leaders attend; and when drivers are needed, the leaders driving have a seat for everyone.
        Registered leaders count only while their Youth Protection Training is current.</p>
      <app-coverage-panel [coverage]="e.coverage" />
    </div>
  }
  <div class="card">
    <h2 style="margin-top:0">Event positions</h2>
    <p class="muted small">Only youth and registered leaders who are attending (RSVP Yes) can hold a position. Event Master and Health Officer can each be held
      by only one person per event. The list of positions is kept on Admin → Groups &amp; positions.</p>
    @for (a of ev()?.assignments ?? []; track a.id) {
      <div class="between" style="border-bottom:1px solid var(--line);padding:.25rem 0">
        <span><strong>{{ a.title }}</strong>: {{ a.displayName }}</span>
        <button class="small secondary" (click)="unassign(a)">Remove</button>
      </div>
    } @empty { <p class="muted small">No positions assigned.</p> }
    <div class="row" style="margin-top:.6rem">
      <label>Attending member <select [(ngModel)]="assignUser"><option [ngValue]="null">—</option>
        @for (u of holders(); track u.userId) { <option [ngValue]="u.userId">{{ u.displayName }} ({{ u.unit }})</option> }</select></label>
      <label>Position <select [(ngModel)]="assignPos"><option [ngValue]="null">—</option>
        @for (p of lookups.data().eventPositions; track p.id) { <option [ngValue]="p.id">{{ p.title }}</option> }</select></label>
      <button style="flex:0 0 auto" (click)="assign()" [disabled]="!assignUser || !assignPos">Assign</button>
    </div>
  </div>

  <div class="between"><h2>Responses ({{ yesCount() }} yes · total {{ total() | currency }})</h2>
    <a class="btn secondary small" [routerLink]="['/events', id(), 'roster']">Print roster</a></div>
  <div class="table-wrap"><table>
    <tr><th>Name</th><th>Type</th><th>RSVP</th><th>Guardian</th><th>Driving</th><th>Answers</th><th>Cost</th><th>Positions</th><th></th></tr>
    @for (r of rows(); track r.userId) {
      <tr>
        <td><a [routerLink]="['/members', r.userId]">{{ r.displayName }}</a><div class="muted small">{{ r.rank }}</div></td>
        <td>{{ types[r.userType] }}</td>
        <td>
          <select [ngModel]="r.rsvp.status" (ngModelChange)="setStatus(r, $event)" style="width:auto">
            @for (s of order; track s) { <option [ngValue]="s">{{ rsvp[s] }}</option> }
          </select>
          <div class="muted small">{{ r.rsvp.createdAt | date: 'short' }}</div>
        </td>
        <td>@if (r.rsvp.requiresGuardianConfirmation) { {{ r.rsvp.guardianConfirmedAt ? '✔' : 'Pending' }} }</td>
        <td>{{ r.rsvp.availableToDrive ? 'Yes (' + (r.rsvp.vehicleSeats ?? '?') + ' seats)' : r.rsvp.contactIfAssistanceRequired ? 'Contact if needed' : '' }}</td>
        <td class="small">@for (a of r.rsvp.answers; track a.questionId) { <div>{{ answerText(a) }}</div> }
          @for (d of r.rsvp.documents; track d.documentId) { <div style="display:flex;align-items:center;gap:.4rem;margin:.15rem 0"><app-doc-thumb [docId]="d.documentId" [contentType]="d.contentType" [size]="24" /><a href="" (click)="$event.preventDefault(); api.openDocument(d.documentId, d.contentType)">{{ d.title || d.fileName }}</a></div> }</td>
        <td>{{ r.cost | currency }}</td>
        <td class="small">@for (p of r.positions; track p.id) { <div>{{ p.title }}</div> }</td>
        <td><button class="small secondary" (click)="lock(r)">{{ r.rsvp.isLocked ? 'Unlock' : 'Lock' }}</button></td>
      </tr>
    } @empty { <tr><td colspan="9" class="muted">No responses yet.</td></tr> }
  </table></div>`,
})
export class EventManagePage {
  api = inject(Api);
  lookups = inject(LookupService);
  id = input.required<string>();
  ev = signal<any>(null);
  rows = signal<any[]>([]);
  err = signal('');
  assignUser: number | null = null; assignPos: number | null = null;
  /** Attending youth and registered leaders. */
  holders = () => (this.ev()?.attendees ?? []).filter((u: any) => canHoldEventPosition(u.userType));
  rsvp = rsvpLabels; types = userTypeLabels; order = rsvpOrder;
  yesCount = () => this.rows().filter(r => r.rsvp.status === 1).length;
  total = () => this.rows().reduce((s, r) => s + (r.cost || 0), 0);

  ngOnInit() { this.load(); this.lookups.load(); this.lookups.loadDirectory(); }
  async load() {
    const [ev, rows] = await Promise.all([this.api.get(`/api/events/${this.id()}`), this.api.get(`/api/events/${this.id()}/rsvps`)]);
    this.ev.set(ev); this.rows.set(rows);
  }
  answerText(a: any) {
    const q = this.ev()?.questions.find((x: any) => x.id === a.questionId);
    if (!q) return '';
    if (q.type === 1) return `${q.text}: ${a.boolValue ? 'Yes' : 'No'}`;
    const names = a.optionIds.map((id: number, i: number) => (q.type === 4 ? `${i + 1}. ` : '') + (q.options.find((o: any) => o.id === id)?.text ?? '?'));
    return `${q.text}: ${names.join(', ')}`;
  }
  async run(f: () => Promise<any>) { this.err.set(''); try { await f(); await this.load(); } catch (e) { this.err.set(errorText(e)); } }
  assign() { this.run(() => this.api.post(`/api/events/${this.id()}/assignments`, { userId: this.assignUser, position: this.assignPos })); }
  unassign(a: any) {
    if (confirm(`Remove ${a.displayName} as ${a.title}?`)) this.run(() => this.api.delete(`/api/events/${this.id()}/assignments/${a.id}`));
  }
  lock(r: any) { this.run(() => this.api.put(`/api/events/${this.id()}/rsvp/${r.userId}/lock?locked=${!r.rsvp.isLocked}`)); }
  setStatus(r: any, status: number) {
    const x = r.rsvp;
    this.run(() => this.api.post(`/api/events/${this.id()}/rsvp/${r.userId}`, {
      status, availableToDrive: x.availableToDrive, vehicleSeats: x.vehicleSeats, contactIfAssistanceRequired: x.contactIfAssistanceRequired,
      emergencyContactUserId: x.emergencyContactUserId, notes: x.notes, answers: x.answers, documentIds: x.documents.map((d: any) => d.documentId)
    }));
  }
}
