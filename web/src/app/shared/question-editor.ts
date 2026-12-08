import { Component, inject, input, signal, viewChild } from '@angular/core';
import { CurrencyPipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Api } from '../core/api';
import { Auth } from '../core/auth';
import { entries, flip, hasFlag, questionTypeLabels } from '../core/enums';
import { ListDialog } from './list-dialog';
import { questionAudience } from './question-form';

/**
 * Edits the questions asked on an event RSVP or a post: Yes/No, select one, select many and rank choice, with options
 * typed in or taken from a managed list (Event Managers). Costs are only for events. Edits the array in place.
 */
@Component({
  selector: 'app-question-editor',
  imports: [FormsModule, CurrencyPipe, ListDialog],
  template: `
  <div class="card">
    <div class="between"><h2 style="margin:0">Questions</h2><button type="button" class="small secondary" (click)="add()">+ Question</button></div>
    @if (intro()) { <p class="small muted">{{ intro() }}</p> }
    @for (q of questions(); track $index; let qi = $index) {
      <div class="card" style="background:#faf8f3">
        <div class="row">
          <label style="flex:3">Question <input [(ngModel)]="q.text" placeholder="T-shirt size"></label>
          <label>Type <select [(ngModel)]="q.type">@for (t of qtypes; track t.value) { <option [ngValue]="t.value">{{ t.label }}</option> }</select></label>
          <label class="check" style="flex:0 0 auto"><input type="checkbox" [(ngModel)]="q.isRequired">Required</label>
        </div>
        <div class="small"><span class="muted">For:</span>
          @for (a of audience; track a.value) {
            <label class="check" style="display:inline-flex;margin-right:1rem"><input type="checkbox" [checked]="hasFlag(q.forUserTypes ?? 0, a.value)" [disabled]="locked()"
              (change)="q.forUserTypes = flip(q.forUserTypes ?? 0, a.value)">{{ a.label }}</label>
          }
          <span class="muted">{{ q.forUserTypes ? '' : '(none ticked = everyone)' }}</span>
        </div>
        @if (showCosts() && q.type === 1) { <label style="max-width:200px">Cost if Yes <input type="number" step="0.01" [(ngModel)]="q.yesCost" [disabled]="locked()"></label> }
        @if (q.type === 3 || q.type === 4) {
          <label style="max-width:260px">{{ q.type === 4 ? 'Number of items to rank' : 'Max selections (0 = no limit)' }} <input type="number" min="0" [(ngModel)]="q.choiceCount"></label>
        }
        @if (q.type !== 1 && canUseLists()) {
          <div class="row" style="align-items:flex-end">
            <label style="flex:2">Options
              <select [ngModel]="q.listId ?? null" (ngModelChange)="useList(q, $event)">
                <option [ngValue]="null">Typed in below</option>
                @for (l of lists(); track l.id) { <option [ngValue]="l.id">From the list "{{ l.name }}" ({{ l.itemCount }})</option> }
              </select></label>
            @if (q.listId) { <button type="button" class="small secondary" style="flex:0 0 auto" (click)="editList(q)">Edit list items</button> }
            <button type="button" class="small secondary" style="flex:0 0 auto" (click)="newList(q)">New list…</button>
          </div>
        }
        @if (q.type !== 1 && q.listId) {
          <div class="small" style="margin:.4rem 0">
            @for (it of listItems()[q.listId] ?? []; track it.id) {
              <div class="title-row">@if (it.iconUrl) { <img class="patch" [src]="it.iconUrl" alt=""> }<span>{{ it.name }}</span>
                @if (showCosts() && it.cost) { <span class="muted">+{{ it.cost | currency }}</span> }</div>
            } @empty { <span class="muted">This list has no items yet.</span> }
            <div class="muted" style="margin-top:.3rem">The options are the list's items{{ showCosts() ? ' (name and cost)' : '' }}. They update when the list changes.</div>
          </div>
        }
        @if (q.type !== 1 && !q.listId) {
          @for (o of q.options; track $index; let oi = $index) {
            <div class="row">
              <label style="flex:3">Option <input [(ngModel)]="o.text"></label>
              @if (showCosts()) { <label>Additional cost <input type="number" step="0.01" [(ngModel)]="o.additionalCost" [disabled]="locked()"></label> }
              <button type="button" class="small secondary" style="flex:0 0 auto" (click)="q.options.splice(oi, 1)">×</button>
            </div>
          }
          <button type="button" class="small secondary" (click)="q.options.push({ text: '', additionalCost: 0 })">+ Option</button>
          <label style="margin-top:.5rem">Or paste options, one per line{{ showCosts() ? ' (optionally "Name | cost")' : '' }}
            <textarea [(ngModel)]="q.bulk" style="min-height:50px"></textarea></label>
          @if (q.bulk) { <button type="button" class="small secondary" (click)="importOptions(q)">Add pasted options</button> }
        }
        <div style="margin-top:.5rem"><button type="button" class="small danger" (click)="questions().splice(qi, 1)">Remove question</button></div>
      </div>
    }
  </div>
  <app-list-dialog (saved)="listSaved($event)" />`,
})
export class QuestionEditor {
  private api = inject(Api);
  private auth = inject(Auth);
  /** The questions being edited (changed in place). */
  questions = input.required<any[]>();
  showCosts = input(false);
  /** Who each question is for and its costs are shown but can't be changed (youth editors); new ones cost nothing. */
  locked = input(false);
  intro = input('');
  qtypes = entries(questionTypeLabels);
  audience = questionAudience; hasFlag = hasFlag; flip = flip;

  /** Managed lists (Lists tab) are for Event Managers. */
  canUseLists = () => this.auth.has(this.auth.roles.EventManager);
  lists = signal<any[]>([]);
  listItems = signal<Record<number, any[]>>({});
  private listDlg = viewChild.required(ListDialog);
  /** The question waiting for a list being created in the dialog. */
  private listFor: any = null;

  ngOnInit() {
    if (!this.canUseLists()) return;
    this.loadLists();
    for (const id of new Set<number>(this.questions().map(q => q.listId).filter(Boolean))) this.loadListItems(id);
  }

  async loadLists() { this.lists.set(await this.api.get('/api/lists').catch(() => [])); }
  async loadListItems(id: number) {
    const l = await this.api.get(`/api/lists/${id}`).catch(() => null);
    if (l) this.listItems.update(m => ({ ...m, [id]: l.items }));
  }
  useList(q: any, id: number | null) { q.listId = id; if (id) this.loadListItems(id); }
  editList(q: any) { this.listFor = null; this.listDlg().open(q.listId); }
  newList(q: any) { this.listFor = q; this.listDlg().open(null, q.text?.trim() ?? ''); }
  async listSaved(id: number) {
    if (this.listFor) { this.listFor.listId = id; this.listFor = null; }
    await this.loadLists();
    await this.loadListItems(id);
  }

  add() { this.questions().push({ text: '', type: 2, isRequired: false, yesCost: 0, choiceCount: 0, options: [], listId: null, forUserTypes: 0 }); }
  importOptions(q: any) {
    for (const line of (q.bulk as string).split('\n').map(l => l.trim()).filter(Boolean)) {
      const [text, cost] = line.split('|').map(s => s.trim());
      q.options.push({ text, additionalCost: this.showCosts() && !this.locked() ? Number(cost) || 0 : 0 });
    }
    q.bulk = '';
  }
}
