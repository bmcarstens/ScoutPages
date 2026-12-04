import { Component, ElementRef, inject, output, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, errorText } from '../core/api';

/** Asks who is responsible for an item before checking it out (Quartermasters, and leaders handling event equipment). */
@Component({
  selector: 'app-checkout-dialog',
  imports: [FormsModule],
  template: `
  <dialog #dlg class="card" style="max-width:460px;width:95vw;padding:1rem">
    <form (ngSubmit)="submit()">
      <h2 style="margin-top:0">Check out {{ title() }}</h2>
      @if (err()) { <div class="error">{{ err() }}</div> }
      <label>Responsible person
        <select name="who" [(ngModel)]="userId">
          <option [ngValue]="null">Me</option>
          @for (p of people(); track p.id) { <option [ngValue]="p.id">{{ p.displayName }}</option> }
        </select>
      </label>
      <p class="small muted">They're responsible for the item until it's checked back in.</p>
      <div class="actions">
        <button type="submit" [disabled]="busy()">Check out</button>
        <button type="button" class="secondary" (click)="dlg.close()">Cancel</button>
      </div>
    </form>
  </dialog>`,
})
export class CheckoutDialog {
  private api = inject(Api);
  done = output<void>();
  private dlg = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');
  title = signal('');
  people = signal<{ id: number; displayName: string }[]>([]);
  err = signal(''); busy = signal(false);
  equipmentId = 0; eventId: number | null = null; userId: number | null = null;

  /** Opens for one item; people are the choices besides you (attendees for event equipment). */
  open(equipmentId: number, title: string, people: { id: number; displayName: string }[], eventId: number | null = null) {
    this.equipmentId = equipmentId; this.eventId = eventId; this.userId = null;
    this.title.set(title); this.people.set(people); this.err.set('');
    this.dlg().nativeElement.showModal();
  }

  async submit() {
    this.busy.set(true); this.err.set('');
    try {
      await this.api.post('/api/equipment/checkout', { equipmentId: this.equipmentId, eventId: this.eventId, userId: this.userId });
      this.dlg().nativeElement.close();
      this.done.emit();
    } catch (e) { this.err.set(errorText(e)); }
    finally { this.busy.set(false); }
  }
}
