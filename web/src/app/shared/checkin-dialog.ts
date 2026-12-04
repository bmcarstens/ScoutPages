import { Component, ElementRef, inject, output, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, errorText } from '../core/api';
import { conditionLabels, entries } from '../core/enums';

/** Asks for the item's current condition and any notes before checking it back in. */
@Component({
  selector: 'app-checkin-dialog',
  imports: [FormsModule],
  template: `
  <dialog #dlg class="card" style="max-width:460px;width:95vw;padding:1rem">
    <form (ngSubmit)="submit()">
      <h2 style="margin-top:0">Check in {{ title() }}</h2>
      @if (err()) { <div class="error">{{ err() }}</div> }
      <label>Current condition *
        <select name="c" [(ngModel)]="condition" required>@for (c of conds; track c.value) { <option [ngValue]="c.value">{{ c.label }}</option> }</select>
      </label>
      <label>Notes on condition (optional)
        <textarea name="n" [(ngModel)]="notes" maxlength="1000" style="min-height:80px" placeholder="Damage, missing or worn parts, needs cleaning…"></textarea>
      </label>
      <div class="actions">
        <button type="submit" [disabled]="busy()">Check in</button>
        <button type="button" class="secondary" (click)="dlg.close()">Cancel</button>
      </div>
    </form>
  </dialog>`,
})
export class CheckinDialog {
  private api = inject(Api);
  done = output<void>();
  private dlg = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');
  title = signal('');
  err = signal(''); busy = signal(false);
  conds = entries(conditionLabels);
  checkoutId = 0; condition = 2; notes = '';

  /** Opens for one checkout, starting from the item's last recorded condition. */
  open(checkoutId: number, title: string, condition: number) {
    this.checkoutId = checkoutId; this.title.set(title); this.condition = condition; this.notes = ''; this.err.set('');
    this.dlg().nativeElement.showModal();
  }

  async submit() {
    this.busy.set(true); this.err.set('');
    try {
      await this.api.post(`/api/equipment/checkouts/${this.checkoutId}/checkin`, { condition: this.condition, notes: this.notes || null });
      this.dlg().nativeElement.close();
      this.done.emit();
    } catch (e) { this.err.set(errorText(e)); }
    finally { this.busy.set(false); }
  }
}
