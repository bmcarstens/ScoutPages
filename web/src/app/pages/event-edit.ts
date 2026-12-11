import { Component, computed, inject, input, signal, viewChild } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Api, errorText } from '../core/api';
import { Auth } from '../core/auth';
import { EditorsPanel } from '../shared/editors-panel';
import { BrandingService } from '../core/branding';
import { LookupService } from '../core/lookups';
import { MarkdownEditor } from '../shared/markdown';
import { DocumentPicker, PickerDoc } from '../shared/document-picker';
import { QuestionEditor, listChoices } from '../shared/question-editor';
import { IconSelect, iconOptions } from '../shared/icon-select';
import { entries, questionTypeLabels, userTypeOptions } from '../core/enums';
import { flip, hasFlag, UserType } from '../core/enums';

import { toIso, toLocal } from '../core/schedule';

@Component({
  imports: [NgTemplateOutlet, FormsModule, RouterLink, MarkdownEditor, DocumentPicker, QuestionEditor, IconSelect, EditorsPanel],
  template: `
  @if (!m()) { <h1>{{ id() ? 'Edit event' : 'New event' }}</h1> }
  @if (m(); as m) {
  <form (ngSubmit)="save()">
    <ng-template #saveButtons>
      @if (!manage()) {
        <button type="submit" [disabled]="busy()">Save event</button>
      } @else if (m.isPublished) {
        <button type="submit" [disabled]="busy()">Save event</button>
        <button type="button" class="secondary" [disabled]="busy()" (click)="saveAs(false)" title="Hide it again from members">Unpublish (back to draft)</button>
      } @else {
        <button type="button" [disabled]="busy()" (click)="saveAs(true)">Publish</button>
        <button type="submit" class="secondary" [disabled]="busy()">Save draft</button>
      }
    </ng-template>
    <div class="between">
      <h1>{{ id() ? 'Edit event' : 'New event' }}</h1>
      <div class="actions"><ng-container *ngTemplateOutlet="saveButtons" /></div>
    </div>
    @if (err()) { <div class="error">{{ err() }}</div> }
    <div class="card">
      <div class="edit-grid wide">
        <label>Title * <input name="t" [(ngModel)]="m.title" required></label>
        <label>Location (the full address, for the map) <input name="loc" [(ngModel)]="m.location" maxlength="500"
          placeholder="Camp Example, 1234 Forest Rd, Springfield, IL 62701"></label>
      </div>
      <label>Description</label>
      <app-markdown-editor name="d" [(value)]="m.description"
        [images]="{ attached: docs.attached(), canBrowse: manage(), uploadPublic: manage() && m.isPublic }" (imageAdded)="imageAdded($event)" />
    </div>

    <div class="card">
      @if (youth()) { <p class="small muted" style="margin-top:0">🔒 Only adults change when it is, who it's for, its requirements, options and costs.</p> }
      <fieldset class="plain" [disabled]="youth()">
      <div class="edit-grid">
        <section>
          <h3>When</h3>
          <label>Starts * <input type="datetime-local" name="s" [ngModel]="m.start" (ngModelChange)="startChanged($event)" required></label>
          <label>Ends * <input type="datetime-local" name="e" [(ngModel)]="m.end" required></label>
          <label>RSVP by (blank = until it ends) <input type="datetime-local" name="rb" [(ngModel)]="m.rsvpBy"></label>
          @if (manage()) {
            <label title="A published event stays hidden from members and visitors until then">Show on (blank = when published)
              <input type="datetime-local" name="so" [(ngModel)]="m.showOn"></label>
          }
        </section>
        <section>
          <h3>Who</h3>
          <div class="small muted">Who should RSVP</div>
          @for (o of types; track o.value) { <label class="check"><input type="checkbox" [checked]="hasFlag(m.rsvpUserTypes, o.value)" (change)="m.rsvpUserTypes = flip(m.rsvpUserTypes, o.value)">{{ o.label }}</label> }
          @if (lookups.data().units.length) {
            <div class="small muted" style="margin-top:.5rem">Dens / patrols (none = everyone)</div>
            @for (u of lookups.data().units; track u.id) { <label class="check"><input type="checkbox" [checked]="m.unitIds.includes(u.id)" (change)="toggleUnit(u.id)">{{ u.name }}</label> }
          }
        </section>
        <section>
          <h3>Requirements</h3>
          <label>Minimum age <input type="number" name="ma" [(ngModel)]="m.minAge" min="0"></label>
          <label>Minimum rank
            <app-icon-select name="mr" [(ngModel)]="m.minRankId" [options]="rankOptions()" placeholder="None" ariaLabel="Minimum rank" /></label>
          <label>Swim classification
            <select name="sc" [(ngModel)]="m.swimClassificationId"><option [ngValue]="null">None</option>
              @for (r of lookups.data().swimClassifications; track r.id) { <option [ngValue]="r.id">{{ r.title }}</option> }
            </select></label>
        </section>
        <section>
          <h3>Options</h3>
          @if (manage()) { <label class="check"><input type="checkbox" name="pub" [(ngModel)]="m.isPublic">Public (shown on the public home page)</label> }
          <label class="check"><input type="checkbox" name="dn" [(ngModel)]="m.driversNeeded">Drivers needed (attending leaders are asked whether they can
            drive and how many seats they have; their seats must fit everyone attending)</label>
          <label class="check"><input type="checkbox" name="att" [(ngModel)]="m.attendanceEnabled">Take attendance (Event Managers and the Event Master mark who's there)</label>
          @if (m.attendanceEnabled) {
            <label class="check" style="margin-left:1.6rem"><input type="checkbox" name="sci" [(ngModel)]="m.selfCheckIn">Members can check themselves in
              (on the event page or with its QR code, from 2 hours before it starts)</label>
          }
          @if (brand.equipmentEnabled()) {
            <label class="check"><input type="checkbox" name="eq" [(ngModel)]="m.equipmentRequired">Equipment required (the outing needs unit gear such as tents or stoves)</label>
          }
        </section>
      </div>
      </fieldset>
    </div>

    <div class="card">
      <div class="between"><h2 style="margin:0">Costs @if (youth()) {🔒}</h2>@if (!youth()) {<button type="button" class="small secondary" (click)="m.costs.push({ label: '', amount: 0, appliesUntil: '', appliesToUserTypes: 0 })">+ Price tier</button>}</div>
      @if (youth() && !m.costs.length) { <p class="muted small">Free.</p> }
      <fieldset class="plain" [disabled]="youth()">
      <p class="muted small">The price that applies is based on the date the member first RSVPs "Yes". Leave "RSVP by" blank for the final price.</p>
      @for (c of m.costs; track $index) {
        <div class="row">
          <label>Label <input [name]="'cl' + $index" [(ngModel)]="c.label" placeholder="Early bird"></label>
          <label>Amount <input type="number" step="0.01" [name]="'ca' + $index" [(ngModel)]="c.amount"></label>
          <label>If RSVP'd by <input type="datetime-local" [name]="'cu' + $index" [(ngModel)]="c.appliesUntil"></label>
          <label>Applies to
            <select [name]="'ct' + $index" [(ngModel)]="c.appliesToUserTypes"><option [ngValue]="0">Everyone</option>
              @for (o of types; track o.value) { <option [ngValue]="o.value">{{ o.label }}</option> }
            </select></label>
          @if (!youth()) { <button type="button" class="small danger" style="flex:0 0 auto" (click)="m.costs.splice($index, 1)">Remove</button> }
        </div>
      }
      </fieldset>
    </div>

    <app-question-editor [questions]="m.questions" [showCosts]="true" [locked]="youth()" />

    <div class="card">
      <h2 style="margin-top:0">Documents</h2>
      <app-document-picker #docs [(ids)]="m.documentIds" [(focusId)]="m.focusDocumentId" [known]="known()" kind="event" [canPublish]="manage()" />
    </div>

    <ng-container *ngTemplateOutlet="saveButtons" />
    @if (!manage()) { <p class="small muted">You're an editor of this event: an Event Manager publishes it and manages its RSVPs.</p> }
    @else if (!m.isPublished) { <p class="small muted">Drafts are only visible to Event Managers, Content Writers and the event's editors. Members are emailed about the event
      when it's first published (or on "show on"), unless a System Manager has turned event emails off.</p> }

    <a [routerLink]="id() ? ['/events', id()] : ['/events']" style="margin-left:1rem">Cancel</a>
    @if (id() && manage()) { <button type="button" class="danger" style="float:right" (click)="remove()">Delete event</button> }
  </form>
  @if (id() && manage()) { <div style="margin-top:1rem"><app-editors-panel kind="event" [itemId]="id()!" /></div> }
  }`,
  styles: `
    .edit-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(230px, 1fr)); gap: .4rem 1.4rem; align-items: start; }
    .edit-grid.wide { grid-template-columns: minmax(220px, 1fr) minmax(300px, 2fr); }
    @media (max-width: 640px) { .edit-grid.wide { grid-template-columns: 1fr; } }
    .edit-grid section { display: flex; flex-direction: column; gap: .2rem; min-width: 0; }
    .edit-grid h3 { margin: 0 0 .3rem; font-size: 1rem; }
    .edit-grid label { margin: 0 0 .3rem; }
    fieldset.plain { border: 0; margin: 0; padding: 0; min-width: 0; }
    fieldset.plain:disabled input, fieldset.plain:disabled select { opacity: .75; cursor: not-allowed; }
  `,
})
export class EventEditPage {
  brand = inject(BrandingService);
  hasFlag = hasFlag; flip = flip;
  private api = inject(Api);
  private router = inject(Router);
  lookups = inject(LookupService);
  private auth = inject(Auth);
  /** Event Managers publish, delete and choose editors; an event's editors change its details only. */
  manage = () => this.auth.has(this.auth.roles.EventManager);
  /** Youth editors see when, who, requirements, options and costs but can't change them (the server keeps them too). */
  youth = () => !this.manage() && (this.auth.me()?.actualUserType ?? this.auth.me()?.userType) === UserType.Scout;
  id = input<string>();
  m = signal<any>(null);
  /** The event's current attachments, so the picker can name them. */
  known = signal<any[]>([]);
  err = signal(''); busy = signal(false);
  types = userTypeOptions;
  rankOptions = computed(() => iconOptions(this.lookups.data().ranks));

  async ngOnInit() {
    this.lookups.load();
    if (!this.id()) {
      this.m.set({ title: '', description: '', location: '', start: '', end: '', rsvpBy: '', minAge: null, minRankId: null, swimClassificationId: null,
        driversNeeded: false, rsvpUserTypes: 5, unitIds: [], isPublic: false, costs: [], questions: [], documentIds: [], focusDocumentId: null, isPublished: false,
        equipmentRequired: false, showOn: '', attendanceEnabled: false, selfCheckIn: false });
      return;
    }
    const e = await this.api.get(`/api/events/${this.id()}`);
    this.known.set(e.documents);
    this.m.set({
      title: e.title, description: e.description, location: e.location, start: toLocal(e.startDateTime), end: toLocal(e.endDateTime),
      rsvpBy: toLocal(e.rsvpBy), showOn: toLocal(e.showOn), minAge: e.minAge, minRankId: e.minRankId, swimClassificationId: e.swimClassificationId,
      driversNeeded: !!e.driversNeeded, equipmentRequired: e.equipmentRequired, attendanceEnabled: !!e.attendanceEnabled, selfCheckIn: !!e.selfCheckIn, rsvpUserTypes: e.rsvpUserTypes, unitIds: e.units.map((u: any) => u.unitId), isPublic: e.isPublic,
      costs: e.costs.map((c: any) => ({ ...c, appliesUntil: toLocal(c.appliesUntil) })),
      questions: e.questions.map((q: any) => ({ ...q, options: q.options.map((o: any) => ({ ...o })) })),
      documentIds: e.documents.map((d: any) => d.id), focusDocumentId: e.focusDocumentId ?? null, isPublished: e.isPublished !== false
    });

  }

  /**
   * Moving the start moves the end and the RSVP-by date by the same amount, so the event keeps its length. Wall-clock
   * arithmetic (the inputs read as UTC), so a daylight-saving change in between doesn't shift the times by an hour.
   */
  startChanged(value: string) {
    const m = this.m();
    const clock = (local: string) => (local ? Date.parse(local + 'Z') : NaN);
    const delta = clock(value) - clock(m.start);
    m.start = value;
    if (isNaN(delta) || delta === 0) return;
    const shift = (local: string) => (local ? new Date(clock(local) + delta).toISOString().slice(0, 16) : local);
    m.end = shift(m.end); m.rsvpBy = shift(m.rsvpBy);
  }

  toggleUnit(id: number) { const m = this.m(); m.unitIds = m.unitIds.includes(id) ? m.unitIds.filter((x: number) => x !== id) : [...m.unitIds, id]; }
  /** An image put in the description is attached too (so whoever sees the event can open it). */
  imageAdded(d: PickerDoc) {
    const m = this.m();
    if (!m.documentIds.includes(d.id)) m.documentIds = [...m.documentIds, d.id];
    if (!this.known().some(k => k.id === d.id)) this.known.update(k => [...k, d]);
  }
  saveAs(published: boolean) { this.m().isPublished = published; this.save(); }

  async save() {
    const m = this.m();
    this.busy.set(true); this.err.set('');
    const body = {
      title: m.title, description: m.description, location: m.location, startDateTime: toIso(m.start), endDateTime: toIso(m.end),
      rsvpBy: toIso(m.rsvpBy), showOn: toIso(m.showOn), minAge: m.minAge || null, minRankId: m.minRankId, swimClassificationId: m.swimClassificationId,
      driversNeeded: !!m.driversNeeded, equipmentRequired: !!m.equipmentRequired,
      attendanceEnabled: !!m.attendanceEnabled, selfCheckIn: !!m.attendanceEnabled && !!m.selfCheckIn, rsvpUserTypes: m.rsvpUserTypes, isPublic: m.isPublic, unitIds: m.unitIds, documentIds: m.documentIds, focusDocumentId: m.focusDocumentId, isPublished: m.isPublished,
      costs: m.costs.map((c: any) => ({ id: c.id ?? null, label: c.label, amount: +c.amount || 0, appliesUntil: toIso(c.appliesUntil), appliesToUserTypes: c.appliesToUserTypes || 0 })),
      questions: m.questions.map((q: any) => ({ id: q.id ?? null, text: q.text, type: q.type, isRequired: q.isRequired, yesCost: +q.yesCost || 0,
        choiceCount: +q.choiceCount || 0, listId: q.type !== 1 ? q.listId ?? null : null, forUserTypes: q.forUserTypes ?? 0, options: q.options.map((o: any) => ({ id: o.id ?? null, text: o.text, additionalCost: +o.additionalCost || 0 })),
        listItems: listChoices(q, true) }))
    };
    try {
      if (this.id()) { await this.api.put(`/api/events/${this.id()}`, body); this.router.navigate(['/events', this.id()]); }
      else { const r = await this.api.post('/api/events', body); this.router.navigate(['/events', r.id]); }
    } catch (e) { this.err.set(errorText(e)); }
    finally { this.busy.set(false); }
  }

  async remove() {
    if (!confirm('Delete this event? It will be hidden (records are kept).')) return;
    await this.api.delete(`/api/events/${this.id()}`);
    this.router.navigateByUrl('/events');
  }
}
