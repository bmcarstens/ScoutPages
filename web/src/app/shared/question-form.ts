import { Component, input } from '@angular/core';
import { CurrencyPipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { IconOption, IconSelect } from './icon-select';

/** One answer being filled in: Yes/No, or the chosen option ids (in order for rank choice). */
export interface AnswerModel { questionId: number; boolValue: boolean | null; optionIds: (number | undefined)[] }

/** An answer model for each question, starting from saved answers (event RSVPs, post responses). */
export function answerModels(questions: any[], saved: { questionId: number; boolValue?: boolean | null; optionIds?: number[] }[] = []) {
  const answers: Record<number, AnswerModel> = {};
  for (const q of questions) {
    const a = saved.find(x => x.questionId === q.id);
    answers[q.id] = { questionId: q.id, boolValue: a?.boolValue ?? null, optionIds: [...(a?.optionIds ?? [])] };
  }
  return answers;
}

/** Who a question is for (forUserTypes flags; 0 = everyone). */
export const questionAudience = [{ value: 1, label: 'Youth' }, { value: 2, label: 'Unit Adults' }, { value: 4, label: 'Unit Leaders' }];

/** Whether a question is asked of this member type (questions marked for some types only). */
export const appliesTo = (q: any, userType: number | null | undefined) =>
  !q.forUserTypes || userType == null || (q.forUserTypes & userType) !== 0;

/** The answers ready to send: only questions asked of this member type, unanswered ones left out, empty rank slots removed. */
export function answersToSend(answers: Record<number, AnswerModel>, questions?: any[], userType?: number | null) {
  const asked = questions ? new Set(questions.filter(q => appliesTo(q, userType)).map(q => q.id)) : null;
  return Object.values(answers).filter(a => !asked || asked.has(a.questionId))
    .map(a => ({ questionId: a.questionId, boolValue: a.boolValue, optionIds: a.optionIds.filter((x): x is number => x !== undefined) }))
    .filter(a => a.boolValue !== null || a.optionIds.length);
}

/** Required questions (asked of this member type) that still need an answer. */
export function missingRequired(questions: any[], answers: Record<number, AnswerModel>, userType?: number | null) {
  return questions.filter(q => appliesTo(q, userType) && q.isRequired
    && (q.type === 1 ? answers[q.id]?.boolValue == null : !answers[q.id]?.optionIds.some(x => x !== undefined)));
}

/**
 * Answers to questions (event RSVPs and post surveys): Yes/No, select one, select many and rank choice, with list
 * item icons. Costs are shown for events.
 */
@Component({
  selector: 'app-question-form',
  imports: [FormsModule, CurrencyPipe, IconSelect],
  template: `
  @for (q of asked(); track q.id) {
    <div style="margin:.6rem 0">
      <div><strong>{{ q.text }}</strong> {{ q.isRequired ? '*' : '' }}
        @if (showCosts() && q.type === 1 && q.yesCost) { <span class="muted small">(Yes adds {{ q.yesCost | currency }})</span> }
        @if (q.type === 4) { <span class="muted small">Rank your top {{ q.choiceCount || q.options.length }}</span> }
        @if (q.type === 3 && q.choiceCount) { <span class="muted small">Choose up to {{ q.choiceCount }}</span> }
      </div>
      @switch (q.type) {
        @case (1) {
          <label class="check"><input type="radio" [name]="'q' + q.id + '-' + key()" [value]="true" [(ngModel)]="answers()[q.id].boolValue">Yes</label>
          <label class="check"><input type="radio" [name]="'q' + q.id + '-' + key()" [value]="false" [(ngModel)]="answers()[q.id].boolValue">No</label>
        }
        @case (2) {
          <app-icon-select [options]="choices(q)" [emptyValue]="undefined" [ariaLabel]="q.text"
            [ngModel]="answers()[q.id].optionIds[0]" (ngModelChange)="answers()[q.id].optionIds = $event ? [$event] : []" />
        }
        @case (3) {
          @for (o of q.options; track o.id) {
            <label class="check"><input type="checkbox" [checked]="answers()[q.id].optionIds.includes(o.id)" (change)="toggle(answers()[q.id], o.id)">
              @if (o.iconUrl) { <img class="patch" [src]="o.iconUrl" alt=""> }{{ o.text }}{{ showCosts() && o.additionalCost ? ' (+' + (o.additionalCost | currency) + ')' : '' }}</label>
          }
        }
        @case (4) {
          <div class="rank-list">
            @for (rank of rankSlots(q); track $index) {
              <label class="rank-slot"><span class="rank-num">{{ $index + 1 }}.</span>
                <app-icon-select [options]="choices(q)" [emptyValue]="undefined" [ariaLabel]="q.text + ', choice ' + ($index + 1)"
                  [ngModel]="answers()[q.id].optionIds[$index]" (ngModelChange)="setRank(answers()[q.id], $index, $event)" />
              </label>
            }
          </div>
        }
      }
    </div>
  }`,
  styles: `
    .rank-list { display: flex; flex-direction: column; gap: .3rem; max-width: 420px; }
    .rank-slot { display: flex; align-items: center; gap: .5rem; margin: 0; }
    .rank-slot app-icon-select { flex: 1 1 auto; min-width: 0; }
    .rank-num { flex: 0 0 1.6rem; text-align: right; font-weight: 600; }
  `,
})
export class QuestionForm {
  questions = input<any[]>([]);
  /** Answer models by question id (see answerModels); edited in place. */
  answers = input.required<Record<number, AnswerModel>>();
  showCosts = input(false);
  /** The member answering: questions marked for other member types are left out. */
  userType = input<number | null>(null);
  asked = () => this.questions().filter(q => appliesTo(q, this.userType()));
  /** Makes radio-button names unique when several forms are on one page (one per person). */
  key = input<string | number>('');

  private money = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' });
  private cache = new WeakMap<any, IconOption[]>();
  /** Drop-down choices for a question's options (icons, and extra costs for events). */
  choices(q: any): IconOption[] {
    let c = this.cache.get(q);
    if (!c) {
      c = q.options.map((o: any) => ({ value: o.id, iconUrl: o.iconUrl,
        label: o.text + (this.showCosts() && o.additionalCost ? ` (+${this.money.format(o.additionalCost)})` : '') }));
      this.cache.set(q, c!);
    }
    return c!;
  }
  rankSlots = (q: any) => Array.from({ length: Math.min(q.choiceCount || q.options.length, q.options.length) });
  toggle(a: AnswerModel, id: number) { a.optionIds = a.optionIds.includes(id) ? a.optionIds.filter(x => x !== id) : [...a.optionIds, id]; }
  setRank(a: AnswerModel, i: number, id: number | undefined) {
    const arr = [...a.optionIds];
    if (id !== undefined) { const dup = arr.indexOf(id); if (dup >= 0 && dup !== i) arr[dup] = undefined; }
    arr[i] = id; a.optionIds = arr;
  }
}
