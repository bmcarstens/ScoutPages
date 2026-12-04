import { Component, computed, inject, input, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Api, errorText } from '../core/api';
import { rsvpLabels, userTypeLabels } from '../core/enums';
import { EventQr } from '../shared/event-qr';

/**
 * Taking attendance (Event Managers and the event's Event Master): everyone who responded or is checked in, grouped by
 * den/patrol, with a Present toggle. Anyone else can be added (they came without responding).
 */
@Component({
  imports: [RouterLink, DatePipe, FormsModule, EventQr],
  template: `
  <a [routerLink]="['/events', id()]">← Event</a>
  @if (err()) { <div class="error">{{ err() }}</div> }
  @if (data(); as d) {
    <div class="between"><h1>Attendance: {{ d.title }}</h1>
      <span class="actions"><app-event-qr [eventId]="d.id" [title]="d.title" [checkIn]="d.selfCheckIn" />
        <button class="small secondary" (click)="api.download('/api/events/' + d.id + '/attendance?format=csv')">Download CSV</button></span></div>
    <p class="muted">{{ d.startDateTime | date: 'EEE MMM d, h:mm a' }} · <strong>{{ presentCount() }}</strong> present of {{ d.people.length }} listed.
      @if (d.selfCheckIn) { Members can also check themselves in on the event page (or with the QR code). }</p>
    <input type="search" [ngModel]="q()" (ngModelChange)="q.set($event)" placeholder="Find someone" aria-label="Find someone" style="max-width:360px">
    @for (g of groups(); track g.unit) {
      <h2 class="group-heading">{{ g.unit }}</h2>
      <div class="card" style="padding:.3rem .8rem">
        @for (p of g.people; track p.userId) {
          <label class="between admin-row attendance-row" [class.present]="p.present">
            <span><input type="checkbox" [checked]="p.present" [disabled]="busy() === p.userId" (change)="set(p, !p.present)">
              <strong>{{ p.displayName }}</strong>
              <span class="small muted"> {{ types[p.userType] }}{{ p.rsvpStatus ? ' · RSVP: ' + rsvp[p.rsvpStatus] : ' · no RSVP' }}</span></span>
            @if (p.present) {
              <span class="small muted">{{ p.checkedInAt | date: 'h:mm a' }} · {{ p.selfCheckIn ? 'checked in' : (p.recordedBy ? 'by ' + p.recordedBy : 'marked') }}</span>
            }
          </label>
        }
      </div>
    } @empty { <p class="muted">{{ q() ? 'Nobody matches.' : 'Nobody has responded yet. Add people below.' }}</p> }
    <div class="card">
      <h2 style="margin-top:0">Add someone who's here</h2>
      <div class="row" style="align-items:flex-end">
        <label>Member <select [(ngModel)]="addId"><option [ngValue]="null">Choose…</option>
          @for (o of d.others; track o.id) { <option [ngValue]="o.id">{{ o.displayName }} ({{ types[o.userType] }})</option> }</select></label>
        <button type="button" [disabled]="!addId" (click)="add()">Mark present</button>
      </div>
    </div>
  }`,
  styles: [`.attendance-row { cursor: pointer; padding: .45rem 0; } .attendance-row input { width: 1.3rem; height: 1.3rem; vertical-align: middle; margin-right: .4rem; }
    .attendance-row.present strong { color: var(--green-2); }`],
})
export class EventAttendancePage {
  api = inject(Api);
  id = input.required<string>();
  data = signal<any>(null);
  err = signal('');
  busy = signal<number | null>(null);
  q = signal('');
  addId: number | null = null;
  types = userTypeLabels; rsvp = rsvpLabels;

  presentCount = computed(() => (this.data()?.people ?? []).filter((p: any) => p.present).length);
  groups = computed(() => {
    const q = this.q().trim().toLowerCase();
    const people = (this.data()?.people ?? []).filter((p: any) => !q || p.displayName.toLowerCase().includes(q));
    const units = [...new Set<string>(people.map((p: any) => p.unit))];
    return units.map(unit => ({ unit, people: people.filter((p: any) => p.unit === unit) }));
  });

  async ngOnInit() { await this.load(); }

  private async load() {
    try { this.data.set(await this.api.get(`/api/events/${this.id()}/attendance`)); } catch (e) { this.err.set(errorText(e)); }
  }

  async set(p: any, present: boolean) {
    this.busy.set(p.userId); this.err.set('');
    try {
      const r = await this.api.put<any>(`/api/events/${this.id()}/attendance/${p.userId}`, { present });
      this.data.update(d => ({ ...d, people: d.people.map((x: any) => x.userId === p.userId
        ? { ...x, present: r.present, checkedInAt: r.checkedInAt, selfCheckIn: false, recordedBy: r.present ? 'you' : null } : x) }));
    } catch (e) { this.err.set(errorText(e)); }
    this.busy.set(null);
  }

  async add() {
    if (!this.addId) return;
    try {
      await this.api.put(`/api/events/${this.id()}/attendance/${this.addId}`, { present: true });
      this.addId = null;
      await this.load();
    } catch (e) { this.err.set(errorText(e)); }
  }
}
