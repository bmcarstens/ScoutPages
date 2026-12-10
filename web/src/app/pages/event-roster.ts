import { Component, inject, input, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { Api, errorText } from '../core/api';
import { HealthAccess } from '../shared/health-access';
import { userTypeLabels } from '../core/enums';

@Component({
  imports: [RouterLink, DatePipe],
  template: `
  <div class="no-print between">
    <a [routerLink]="['/events', id()]">← Back to event</a>
    <div class="actions">
      <button class="small" (click)="print()">Print</button>
      <button class="small secondary" (click)="api.download('/api/events/' + id() + '/roster?format=xlsx')">Download Excel</button>
      <button class="small secondary" (click)="api.download('/api/events/' + id() + '/roster?format=csv')">Download CSV</button>
      @if (data()?.canDownloadHealth) { <button class="small secondary" (click)="health.open('/api/events/' + id() + '/health-forms', 'download', data()!.title + ': health records (PDF)')">Download health records (PDF)</button> }
    </div>
  </div>
  @if (err()) { <div class="error">{{ err() }}</div> }
  @if (data(); as d) {
    <h1>{{ d.title }}: Roster</h1>
    <p class="muted">{{ d.startDateTime | date: 'EEE MMM d, y h:mm a' }} – {{ d.endDateTime | date: 'EEE MMM d h:mm a' }} {{ d.location ? '· ' + d.location : '' }} · {{ d.rows.length }} attending</p>
    <div class="table-wrap"><table>
      <tr><th>Name</th><th>Rank</th><th>Email</th><th>Swim</th><th>Swim date</th><th>Health form</th><th>Form date</th>@if (d.seesAllergies) { <th>Allergies</th> }<th>Emergency contact</th><th>Positions</th>
        @if (d.canDownloadHealth) { <th class="no-print"></th> }</tr>
      @for (r of d.rows; track r.userId) {
        <tr>
          <td>{{ r.name }}<div class="muted small">{{ types[r.userType] }}{{ r.needsConfirmation ? ' · awaiting guardian' : '' }}</div></td>
          <td>{{ r.rank }}</td><td>{{ r.email }}</td><td>{{ r.swimClassification }}</td><td>{{ r.swimClassificationDate | date: 'shortDate' }}</td>
          <td>{{ r.healthFormType }}</td>
          <td [class.expired]="expired(r.healthFormDate)">{{ r.healthFormDate | date: 'shortDate' }}</td>
          @if (d.seesAllergies) { <td class="small" style="white-space:pre-wrap">{{ r.allergies }}</td> }
          <td>{{ r.emergencyContactName }}<div class="small">{{ r.emergencyContactPhone }}</div><div class="small">{{ r.emergencyContactEmail }}</div></td>
          <td class="small">@for (p of r.positions; track p) { <div>{{ p }}</div> }</td>
          @if (d.canDownloadHealth) { <td class="no-print">@if (r.canDownloadHealth) { <button class="small secondary" (click)="health.open('/api/users/' + r.userId + '/health-document', 'view', r.name + ': health form')">Health form</button> }</td> }
        </tr>        @if (hasAnswers(d, r)) {
          <tr class="roster-answers"><td [attr.colspan]="(d.canDownloadHealth ? 11 : 10) - (d.seesAllergies ? 0 : 1)" class="small">
            @for (q of d.questions; track q.id; let i = $index) { @if (r.answers[i]) { <span class="roster-answer"><strong>{{ q.text }}:</strong> {{ r.answers[i] }}</span> } }
          </td></tr>
        }
      }
    </table></div>
  }`,
  styles: [`.expired { color: var(--red); font-weight: 600; }
    tr.roster-answers td { padding-top: 0; color: var(--muted); border-top: 0; }
    .roster-answer { margin-right: 1.2rem; display: inline-block; }`]
})
export class EventRosterPage {
  api = inject(Api);
  health = inject(HealthAccess);
  id = input.required<string>();
  data = signal<any>(null);
  /** Answers to the event's questions go on a second line under the attendee. */
  hasAnswers = (d: any, r: any) => d.questions?.length && r.answers?.some((a: string) => a);
  err = signal('');
  types = userTypeLabels;
  /** Health forms (Annual Health and Medical Record) expire after 12 months. */
  expired = (d?: string) => !!d && (Date.now() - new Date(d).getTime()) > 365 * 864e5;
  async ngOnInit() { try { this.data.set(await this.api.get(`/api/events/${this.id()}/roster`)); } catch (e) { this.err.set(errorText(e)); } }
  print() { window.print(); }
}
