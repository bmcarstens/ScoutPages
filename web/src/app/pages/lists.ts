import { Component, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { Api, errorText } from '../core/api';
import { ListDialog } from '../shared/list-dialog';

/** Event Managers' managed lists: items with a description, cost and icon, used for event questions' options. */
@Component({
  imports: [DatePipe, ListDialog],
  template: `
  <div class="between"><h1>Lists</h1><button (click)="dlg.open(null)">+ New list</button></div>
  <p class="muted small">Lists of items (each with a description, cost and icon) that event questions can use as their options, such as
    T-shirt sizes or meal choices. Type items in or load them from a CSV. Changing a list updates the questions that use it on
    events that haven't ended.</p>
  @if (err()) { <div class="error">{{ err() }}</div> }
  @if (msg()) { <div class="ok">{{ msg() }}</div> }
  <div class="table-wrap"><table>
    <tr><th>List</th><th>Items</th><th>Used by</th><th>Updated</th><th></th></tr>
    @for (l of lists(); track l.id) {
      <tr>
        <td><a href="" (click)="$event.preventDefault(); dlg.open(l.id)"><strong>{{ l.name }}</strong></a>
          @if (l.description) { <div class="muted small">{{ l.description }}</div> }</td>
        <td>{{ l.itemCount }}</td>
        <td>{{ l.questionCount ? l.questionCount + ' question' + (l.questionCount === 1 ? '' : 's') : '—' }}</td>
        <td>{{ (l.updatedAt ?? l.createdAt) | date: 'mediumDate' }}</td>
        <td style="white-space:nowrap"><button class="small secondary" (click)="dlg.open(l.id)">Edit</button>
          <button class="small secondary" (click)="remove(l)">Delete</button></td>
      </tr>
    } @empty { <tr><td colspan="5" class="muted">No lists yet.</td></tr> }
  </table></div>
  <app-list-dialog #dlg (saved)="load()" />`,
})
export class ListsPage {
  private api = inject(Api);
  lists = signal<any[]>([]);
  err = signal(''); msg = signal('');

  ngOnInit() { this.load(); }
  async load() {
    try { this.lists.set(await this.api.get('/api/lists')); } catch (e) { this.err.set(errorText(e)); }
  }
  async remove(l: any) {
    const used = l.questionCount ? ` ${l.questionCount} event question(s) use it; they keep their current options.` : '';
    if (!confirm(`Delete the list "${l.name}"?${used}`)) return;
    this.err.set(''); this.msg.set('');
    try { await this.api.delete(`/api/lists/${l.id}`); this.msg.set(`Deleted "${l.name}".`); await this.load(); }
    catch (e) { this.err.set(errorText(e)); }
  }
}
