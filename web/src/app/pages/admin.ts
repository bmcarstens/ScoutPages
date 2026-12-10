import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { LowerCasePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Api, errorText } from '../core/api';
import { Auth } from '../core/auth';
import { LookupService, Lookups } from '../core/lookups';
import { IconEdit } from '../shared/icon-edit';
import { AdminTabs } from '../shared/admin-tabs';
import { Roles, flip, hasFlag, userTypeLabels, userTypeOptions } from '../core/enums';
import { unitTypeInfo } from '../core/unit-types';

@Component({
  imports: [FormsModule, LowerCasePipe, IconEdit, AdminTabs],
  template: `
  <app-admin-tabs [active]="section()" />
  <p class="muted small">This is a {{ ut().name }} (its type is on the Unit tab), so only {{ ut().name | lowercase }} ranks, {{ unitWord() }}s, positions and health forms are shown.
    <button class="secondary small" (click)="refreshDefaults()" title="Update the ranks, positions, awards, health forms and event position names that match the {{ ut().name | lowercase }} defaults, with their emblems">Refresh unit type defaults</button></p>
  @if (err()) { <div class="error">{{ err() }}</div> }
  @if (msg()) { <div class="ok">{{ msg() }}</div> }
  <div class="stack">
    @switch (section()) {
      @case ('ranks') {
    <div class="card">
      <h2 style="margin-top:0">Ranks <span class="muted small">({{ lookups.data().ranks.length }})</span></h2>
      <p class="muted small">{{ ut().name }} ranks. Add an icon or patch for each; it's shown on youth members' profiles.</p>
      @for (r of lookups.data().ranks; track r.id) {
        <div class="between admin-row"><span>{{ r.title }}</span>
          <span class="actions"><app-icon-edit kind="ranks" [itemId]="r.id" [url]="r.iconUrl" (changed)="lookups.load()" />
            <button class="small secondary" (click)="removeRank(r)" [attr.aria-label]="'Remove ' + r.title">Remove</button></span></div>
      } @empty { <p class="muted small">No ranks.</p> }
      <div class="row" style="align-items:flex-end;margin-top:.6rem">
        <label>New rank <input [(ngModel)]="newRank" maxlength="100" placeholder="Added after the others" (keydown.enter)="addRank()"></label>
        <button style="flex:0 0 auto" (click)="addRank()" [disabled]="!newRank.trim()">Add</button>
      </div>
      <div class="actions" style="margin-top:.6rem">
        @if (ut().ranks; as rs) { <button class="small secondary" (click)="addRanks(rs.key)">Add {{ rs.name }} ranks</button> }
        <button class="small danger" (click)="removeAllRanks()" [disabled]="!lookups.data().ranks.length">Remove all ranks</button>
      </div>
      @if (!ut().ranks) {
        <p class="small muted">A {{ ut().name | lowercase }} unit makes its own ranks, in the order they're added. Removing ranks hides them; members get theirs back if the
          rank is added again.</p>
      } @else {
        <p class="small muted">Adds the official ranks for this {{ ut().name | lowercase }} with their emblems,
          keeping any icon you've uploaded. Removing ranks hides them; members get theirs back if the rank is added again.</p>
      }
    </div>
    <div class="card">
      <h2 style="margin-top:0">Awards <span class="muted small">({{ lookups.data().awards.length }})</span></h2>
      <div style="max-height:320px;overflow:auto">
        @for (w of lookups.data().awards; track w.id) {
          <div class="between admin-row"><span>{{ w.title }} @if (w.description) { <span class="muted small">{{ w.description }}</span> }
            <a href="" class="small" (click)="$event.preventDefault(); removeAward(w.id)">remove</a></span>
            <app-icon-edit kind="awards" [itemId]="w.id" [url]="w.iconUrl" (changed)="lookups.load()" /></div>
        } @empty { <p class="muted small">No awards yet.</p> }
      </div>
      <div class="row" style="margin-top:.6rem">
        <label>Title <input [(ngModel)]="award.title" placeholder="Eagle Scout"></label>
        <label>Description <input [(ngModel)]="award.description"></label>
        <button style="flex:0 0 auto" (click)="addAward()" [disabled]="!award.title">Add</button>
      </div>
      <div class="actions" style="margin-top:.6rem">
        @if (ut().awards; as aw) {
          <button class="small secondary" (click)="addDefaults('awards')">Add {{ aw.name | lowercase }}</button>
        }
        <button class="small danger" (click)="removeAll('awards')" [disabled]="!lookups.data().awards.length">Remove all awards</button>
      </div>
      @if (ut().awards; as aw) {
        <p class="muted small">Give awards to members from their page (Members). "Add {{ aw.name | lowercase }}" adds this unit type's {{ aw.count }} awards
          with their emblems. Removing awards hides them; members get theirs back if the award is added again.</p>
      } @else {
        <p class="muted small">Give awards to members from their page (Members). A {{ ut().name | lowercase }} unit has no common awards: add its own above. Removing
          awards hides them; members get theirs back if the award is added again.</p>
      }
    </div>
      }
      @case ('health') {
    <div class="card">
      <h2 style="margin-top:0">Health forms <span class="muted small">({{ lookups.data().healthFormTypes.length }})</span></h2>
      <p class="muted small">The health forms members record on their profile (Health &amp; safety tab), for this {{ ut().name | lowercase }}.
        A download link lets members get the blank form. Whether members upload the completed file is set on the Unit tab.</p>
      @for (f of lookups.data().healthFormTypes; track f.id) {
        @if (editing?.id === f.id) {
          <div class="admin-row">
            <div class="row">
              <label>Name <input [(ngModel)]="editing!.title" maxlength="150"></label>
              <label style="flex:0 1 9rem">Short name <input [(ngModel)]="editing!.shortTitle" maxlength="30" placeholder="For rosters"></label>
            </div>
            <label>Download link <input type="url" [(ngModel)]="editing!.url" maxlength="500" placeholder="https://…"></label>
            <div class="actions"><button class="small" (click)="saveHealthForm()" [disabled]="!editing!.title.trim()">Save</button>
              <button class="small secondary" (click)="editing = null">Cancel</button></div>
          </div>
        } @else {
          <div class="between admin-row">
            <span>{{ f.title }} @if (f.shortTitle) { <span class="muted small">({{ f.shortTitle }})</span> }
              @if (f.url) { <div class="small"><a [href]="f.url" target="_blank" rel="noopener">Blank form</a></div> }</span>
            <span class="actions"><button class="small secondary" (click)="editing = { id: f.id, title: f.title, shortTitle: f.shortTitle ?? '', url: f.url ?? '' }">Edit</button>
              <button class="small secondary" (click)="removeHealthForm(f)" [attr.aria-label]="'Remove ' + f.title">Remove</button></span>
          </div>
        }
      } @empty { <p class="muted small">No health forms. Members can still record the date they completed one.</p> }
      <div class="row" style="align-items:flex-end;margin-top:.6rem">
        <label>New health form <input [(ngModel)]="newForm.title" maxlength="150" placeholder="Name"></label>
        <label style="flex:0 1 9rem">Short name <input [(ngModel)]="newForm.shortTitle" maxlength="30" placeholder="Optional"></label>
      </div>
      <div class="row" style="align-items:flex-end">
        <label>Download link <input type="url" [(ngModel)]="newForm.url" maxlength="500" placeholder="https://… (optional)"></label>
        <button style="flex:0 0 auto" (click)="addHealthForm()" [disabled]="!newForm.title.trim()">Add</button>
      </div>
      <div class="actions" style="margin-top:.6rem">
        @if (ut().healthForms; as hf) {
          <button class="small secondary" (click)="addHealthForms()">Add {{ hf.name }}</button> }
        <button class="small danger" (click)="removeAllHealthForms()" [disabled]="!lookups.data().healthFormTypes.length">Remove all health forms</button>
      </div>
      @if (ut().healthForms; as hf) {
        <p class="small muted">{{ hf.name }}: this unit type's {{ hf.count }} standard form{{ hf.count === 1 ? '' : 's' }}, with a link to download each.
          Removing a form hides it; members who recorded it get it back if it's added again.</p>
      }
    </div>
      }
      @default {
    <div class="card">
      <h2 style="margin-top:0">{{ unitWord() }}s</h2>
      @for (u of lookups.data().units; track u.id) {
        <div class="between admin-row"><span>{{ u.name }} <a href="" class="small" (click)="$event.preventDefault(); removeUnit(u.id)">remove</a></span>
          <app-icon-edit kind="units" [itemId]="u.id" [url]="u.iconUrl" (changed)="lookups.load()" /></div>
      }
      <div class="row" style="margin-top:.6rem">
        <label>Name <input [(ngModel)]="unit.name" [placeholder]="ut().words.groupExample ?? ''"></label>
        <button style="flex:0 0 auto" (click)="addUnit()" [disabled]="!unit.name">Add</button>
      </div>
    </div>
    <div class="card">
      <h2 style="margin-top:0">Positions <span class="muted small">({{ lookups.data().positions.length }})</span></h2>
      <p class="muted small">Highest first: drag a position (or use ↑ ↓) to change the order. A member without a photo shows the icon of their highest position.</p>
      <div style="max-height:420px;overflow:auto" role="list" aria-label="Positions, highest first">
        @for (p of posOrder(); track p.id; let i = $index) {
          <div class="between admin-row pos-row" role="listitem" draggable="true" [class.dragging]="dragFrom() === i" [class.drop-before]="dropAt() === i && dragFrom() !== null && dragFrom()! > i"
            [class.drop-after]="dropAt() === i && dragFrom() !== null && dragFrom()! < i"
            (dragstart)="dragStart($event, i)" (dragover)="dragOver($event, i)" (drop)="drop($event)" (dragend)="dragEnd()">
            <span class="pos-title"><span class="drag-handle" aria-hidden="true" title="Drag to reorder">⠿</span>{{ p.title }}
              <span class="badge small">{{ types[p.userType] }}</span>
              <a href="" class="small" (click)="$event.preventDefault(); removePos(p.id)">remove</a></span>
            <span class="actions">
              <button class="small secondary" (click)="movePos(i, -1)" [disabled]="i === 0 || saving()" [attr.aria-label]="'Move ' + p.title + ' up'">↑</button>
              <button class="small secondary" (click)="movePos(i, 1)" [disabled]="i === posOrder().length - 1 || saving()" [attr.aria-label]="'Move ' + p.title + ' down'">↓</button>
              <app-icon-edit kind="positions" [itemId]="p.id" [url]="p.iconUrl" (changed)="lookups.load()" /></span></div>
        } @empty { <p class="muted small">No positions yet.</p> }
      </div>
      <div class="row" style="margin-top:.6rem">
        <label>Title <input [(ngModel)]="pos.title"></label>
        <label>For <select [(ngModel)]="pos.userType">@for (o of typeOpts; track o.value) { <option [ngValue]="o.value">{{ o.label }}</option> }</select></label>
        <button style="flex:0 0 auto" (click)="addPos()" [disabled]="!pos.title">Add</button>
      </div>
      <div class="actions" style="margin-top:.6rem">
        @if (ut().positions; as ps) { <button class="small secondary" (click)="addDefaults('positions', ps.key)">Add {{ ps.name }} positions</button> }
        <button class="small danger" (click)="removeAll('positions')" [disabled]="!lookups.data().positions.length">Remove all positions</button>
      </div>
      @if (!ut().positions) {
        <p class="small muted">A {{ ut().name | lowercase }} unit makes its own positions: add them above. Removing positions hides them; members get theirs back if the
          position is added again.</p>
      } @else {
        <p class="small muted">Adds the official youth and adult positions for this {{ ut().name | lowercase }} with their emblems from
          the unit type, keeping any icon you've uploaded. Removing positions hides them; members get theirs back if the position is added again.</p>
      }
    </div>
    <div class="card">
      <h2 style="margin-top:0">Event positions <span class="muted small">({{ lookups.data().eventPositions.length }})</span></h2>
      <p class="muted small">Positions Event Managers give to youth and registered leaders attending an event. The first two are always there and
        named by the {{ ut().name | lowercase }} unit type; the others can be renamed or removed. Positions marked "gives access" (from the unit type)
        let the person see the event's equipment and roster, and keep that when renamed.</p>
      @for (p of lookups.data().eventPositions; track p.id) {
        <div class="between admin-row">
          @if (renamingPos === p.id) {
            <span class="row" style="flex:1;align-items:center;gap:.4rem">
              <input [(ngModel)]="renameTitle" maxlength="100" aria-label="New title" (keydown.enter)="renameEventPos(p)" (keydown.escape)="renamingPos = null">
              <button class="small" style="flex:0 0 auto" (click)="renameEventPos(p)" [disabled]="!renameTitle.trim()">Save</button>
              <button class="small secondary" style="flex:0 0 auto" (click)="renamingPos = null">Cancel</button></span>
          } @else {
            <span>{{ p.title }}
              @if (p.fixed) { <span class="badge" title="Always there; the unit type names it">always there</span> }
              @else if (p.access) { <span class="badge" title="Sees the event's equipment and roster">gives access</span> }</span>
            @if (!p.fixed) {
              <span class="small" style="flex:0 0 auto">
                <a href="" (click)="$event.preventDefault(); startRenameEventPos(p)">rename</a> ·
                <a href="" (click)="$event.preventDefault(); removeEventPos(p)">remove</a></span>
            }
          }
        </div>
      }
      <div class="row" style="margin-top:.6rem">
        <label>Title <input [(ngModel)]="eventPos" maxlength="100" placeholder="Bugler"></label>
        <button style="flex:0 0 auto" (click)="addEventPos()" [disabled]="!eventPos.trim()">Add</button>
      </div>
      <div class="actions" style="margin-top:.4rem">
        <button class="secondary" (click)="addDefaultEventPos()">Add the {{ ut().name | lowercase }} event positions</button>
      </div>
      <p class="small muted">Brings back the unit type's event positions that were removed; renamed ones stay as they are.</p>
    </div>
    <div class="card">
      <h2 style="margin-top:0">Roles <span class="muted small">({{ lookups.data().roles.length }})</span></h2>
      <p class="muted small">Which member types each role can be given to.</p>
      @for (r of lookups.data().roles; track r.id) {
        <div style="margin-bottom:.5rem">
          <strong>{{ r.title }}</strong>
          <div>
            @for (o of typeOpts; track o.value) {
              <label class="check" style="display:inline-flex;margin-right:.8rem">
                <input type="checkbox" [checked]="hasFlag(r.userTypes, o.value)" [disabled]="!canEditRole(r)" (change)="setRoleTypes(r, flip(r.userTypes, o.value))">{{ o.label }}
              </label>
            }
          </div>
        </div>
      }
    </div>
      }
    }
  </div>
  <p class="muted small">Assign roles, positions, ranks, awards, guardians and member types from each member's page (Members).</p>`,
})
/**
 * User Manager, three Admin tabs: Groups & positions (dens/patrols, positions, event positions, roles), Ranks & awards,
 * and Health forms.
 */
export class AdminPage {
  /** Which Admin tab (from the route). */
  section = input<'positions' | 'ranks' | 'health'>('positions');
  private api = inject(Api);
  private auth = inject(Auth);
  lookups = inject(LookupService);
  err = signal(''); msg = signal('');
  unit = { name: '' }; pos = { title: '', userType: 1 }; award = { title: '', description: '' };
  /** The unit's type (its words and the official sets it has). */
  ut = computed(() => this.lookups.data().unitTypeInfo ?? unitTypeInfo(this.lookups.data().unitType));
  types = userTypeLabels; typeOpts = userTypeOptions; hasFlag = hasFlag; flip = flip;
  unitWord = () => this.lookups.groupWord();
  newRank = '';
  canEditRole = (r: { title: string }) => r.title !== Roles.SystemManager || this.auth.has(Roles.SystemManager);
  /** The positions in their order, highest first; rearranged here while dragging, then saved. */
  posOrder = signal<Lookups['positions']>([]);
  dragFrom = signal<number | null>(null);
  dropAt = signal<number | null>(null);
  saving = signal(false);
  constructor() { effect(() => { const p = this.lookups.data().positions; untracked(() => { if (!this.saving()) this.posOrder.set([...p]); }); }); }
  dragStart(e: DragEvent, i: number) {
    this.dragFrom.set(i);
    e.dataTransfer?.setData('text/plain', String(this.posOrder()[i].id));
    if (e.dataTransfer) e.dataTransfer.effectAllowed = 'move';
  }
  dragOver(e: DragEvent, i: number) {
    if (this.dragFrom() === null) return;
    e.preventDefault();
    if (e.dataTransfer) e.dataTransfer.dropEffect = 'move';
    this.dropAt.set(i);
  }
  drop(e: DragEvent) {
    e.preventDefault();
    const from = this.dragFrom(), to = this.dropAt();
    this.dragEnd();
    if (from !== null && to !== null && from !== to) this.reorder(from, to);
  }
  dragEnd() { this.dragFrom.set(null); this.dropAt.set(null); }
  movePos(i: number, by: number) { this.reorder(i, i + by); }
  /** Moves one position and saves the whole order (the list is put back if saving fails). */
  private async reorder(from: number, to: number) {
    const list = [...this.posOrder()];
    if (to < 0 || to >= list.length) return;
    const [moved] = list.splice(from, 1);
    list.splice(to, 0, moved);
    this.posOrder.set(list);
    this.saving.set(true);
    try { await this.run(() => this.api.put('/api/lookups/positions/order', list.map(p => p.id))); }
    finally { this.saving.set(false); this.posOrder.set([...this.lookups.data().positions]); }
  }
  ngOnInit() { this.lookups.load(); }
  async run(f: () => Promise<any>, ok = '') {
    this.err.set(''); this.msg.set('');
    try { await f(); if (ok) this.msg.set(ok); } catch (e) { this.err.set(errorText(e)); }
    await this.lookups.load();
  }
  addUnit() { this.run(async () => { await this.api.post('/api/lookups/units', this.unit); this.unit = { name: '' }; }); }
  removeUnit(id: number) { this.run(() => this.api.delete(`/api/lookups/units/${id}`)); }
  addPos() { this.run(async () => { await this.api.post('/api/lookups/positions', this.pos); this.pos = { ...this.pos, title: '' }; }); }
  addAward() { this.run(async () => { await this.api.post('/api/lookups/awards', this.award); this.award = { title: '', description: '' }; }); }
  removeAward(id: number) { if (confirm('Remove this award from the list? Members who have it keep it.')) this.run(() => this.api.delete(`/api/lookups/awards/${id}`)); }
  eventPos = '';
  addEventPos() { this.run(async () => { await this.api.post('/api/lookups/event-positions', { title: this.eventPos }); this.eventPos = ''; }); }
  renamingPos: number | null = null;
  renameTitle = '';
  startRenameEventPos(p: { id: number; title: string }) { this.renamingPos = p.id; this.renameTitle = p.title; }
  renameEventPos(p: { id: number; title: string }) {
    const title = this.renameTitle.trim();
    if (!title || title === p.title) { this.renamingPos = null; return; }
    this.run(async () => { await this.api.put(`/api/lookups/event-positions/${p.id}`, { title }); this.renamingPos = null; });
  }
  addDefaultEventPos() {
    this.run(async () => {
      const r = await this.api.post<{ added: number; restored: number }>('/api/lookups/event-positions/defaults');
      this.msg.set(r.added || r.restored ? `Added ${r.added} and brought back ${r.restored} event position(s).` : 'All of the unit type\'s event positions are already there.');
    });
  }
  removeEventPos(p: { id: number; title: string }) {
    if (confirm(`Remove ${p.title} from the event positions? Events that already used it keep showing it.`))
      this.run(() => this.api.delete(`/api/lookups/event-positions/${p.id}`));
  }
  /** Updates the items that match the unit type's defaults (names, details, emblems); nothing is added or removed. */
  refreshDefaults() {
    const t = this.ut().name.toLowerCase();
    if (!confirm(`Refresh from the ${t} defaults? Ranks, positions, awards and health forms with the same names as the ${t} defaults get the defaults' spelling, details and emblems (an emblem you uploaded for one of them is replaced). Event Master and Health Officer get the ${t}'s names. Anything else, including items you renamed or added, is left as it is.`)) return;
    this.run(async () => {
      const r = await this.api.post<any>('/api/lookups/refresh-defaults');
      const parts = [['rank', r.ranks], ['position', r.positions], ['award', r.awards], ['health form', r.healthForms], ['event position name', r.eventPositions]]
        .filter(([, n]) => n).map(([w, n]) => `${n} ${w}${n === 1 ? '' : 's'}`);
      this.msg.set(parts.length ? `Updated ${parts.join(', ')} (${r.icons} emblem${r.icons === 1 ? '' : 's'} replaced).` : `Everything that matches the ${t} defaults is already up to date.`);
    });
  }
  /** Adds the official positions (set cub or scouts) or the common awards, with emblems. */
  addDefaults(kind: 'positions' | 'awards', set?: string) {
    this.run(async () => {
      const r = await this.api.post(`/api/lookups/${kind}/defaults${set ? '?set=' + set : ''}`);
      this.msg.set(`${r.set ? r.set + ' ' + kind : 'Awards'}: ${r.added} added, ${r.restored} restored, ${r.icons} emblem${r.icons === 1 ? '' : 's'} set.`
);
    });
  }
  removeAll(kind: 'positions' | 'awards') {
    const n = kind === 'positions' ? this.lookups.data().positions.length : this.lookups.data().awards.length;
    if (!confirm(`Remove all ${n} ${kind}? Members' ${kind} are hidden until they're added again.`)) return;
    this.run(async () => { const r = await this.api.delete(`/api/lookups/${kind}`); this.msg.set(`Removed ${r.removed} ${kind}.`); });
  }
  newForm = { title: '', shortTitle: '', url: '' };
  editing: { id: number; title: string; shortTitle: string; url: string } | null = null;
  addHealthForm() {
    const f = this.newForm;
    this.run(async () => { await this.api.post('/api/lookups/health-forms', f); this.newForm = { title: '', shortTitle: '', url: '' }; }, `${f.title.trim()} added.`);
  }
  saveHealthForm() {
    const f = this.editing!;
    this.run(async () => { await this.api.put(`/api/lookups/health-forms/${f.id}`, f); this.editing = null; }, `${f.title.trim()} saved.`);
  }
  removeHealthForm(f: { id: number; title: string }) {
    if (!confirm(`Remove ${f.title}? Members who recorded it no longer show a form until it's added again.`)) return;
    this.run(() => this.api.delete(`/api/lookups/health-forms/${f.id}`), `${f.title} removed.`);
  }
  removeAllHealthForms() {
    const n = this.lookups.data().healthFormTypes.length;
    if (!confirm(`Remove all ${n} health forms?`)) return;
    this.run(async () => { const r = await this.api.delete('/api/lookups/health-forms'); this.msg.set(`Removed ${r.removed} health forms.`); });
  }
  addHealthForms() {
    this.run(async () => { const r = await this.api.post('/api/lookups/health-forms/defaults'); this.msg.set(`Health forms: ${r.added} added, ${r.restored} restored.`); });
  }
  addRanks(set: string) {
    this.run(async () => {
      const r = await this.api.post(`/api/lookups/ranks/defaults?set=${set}`);
      this.msg.set(`${r.set}: ${r.added} added, ${r.restored} restored, ${r.icons} emblem${r.icons === 1 ? '' : 's'} set.`);
    });
  }
  addRank() {
    const title = this.newRank.trim();
    if (!title) return;
    this.run(async () => { await this.api.post('/api/lookups/ranks', { title }); this.newRank = ''; }, `${title} added.`);
  }
  removeRank(r: { id: number; title: string }) {
    if (!confirm(`Remove ${r.title}? Members with it keep it hidden until it's added again.`)) return;
    this.run(() => this.api.delete(`/api/lookups/ranks/${r.id}`), `${r.title} removed.`);
  }
  removeAllRanks() {
    const n = this.lookups.data().ranks.length;
    if (!confirm(`Remove all ${n} ranks? Members' ranks are hidden until the ranks are added again.`)) return;
    this.run(async () => { const r = await this.api.delete('/api/lookups/ranks'); this.msg.set(`Removed ${r.removed} ranks.`); });
  }
  removePos(id: number) { this.run(() => this.api.delete(`/api/lookups/positions/${id}`)); }
  setRoleTypes(r: { id: number; title: string }, userTypes: number) {
    this.run(() => this.api.put(`/api/lookups/roles/${r.id}`, { userTypes }), `${r.title} updated.`);
  }
}
