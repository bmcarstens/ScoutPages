import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, errorText } from '../core/api';

interface Prefs { events: boolean; posts: boolean; equipment: boolean; messages: boolean }

/**
 * Your automatic email (on your profile): turn off email about events, posts or equipment. Each switch covers the
 * announcement or receipt and the matching reminders. Email people send you, and account email, always comes.
 */
@Component({
  selector: 'app-email-preferences',
  imports: [FormsModule],
  template: `
  @if (prefs(); as p) {
    <div class="card">
      <h2 style="margin-top:0">Email notifications</h2>
      <p class="small muted">Choose the automatic email you get. As a parent or guardian this covers the copies about your Scouts too.
        Email that leaders send you, and sign-in and account email, always comes. Email to a youth member always copies their guardians.</p>
      @if (err()) { <div class="error small">{{ err() }}</div> }
      @if (ok()) { <div class="ok small">{{ ok() }}</div> }
      <label class="check"><input type="checkbox" [(ngModel)]="p.events" (ngModelChange)="save()">Events: new events and RSVP reminders</label>
      <label class="check"><input type="checkbox" [(ngModel)]="p.posts" (ngModelChange)="save()">Posts: new posts and reminders to confirm you've read one</label>
      <label class="check"><input type="checkbox" [(ngModel)]="p.equipment" (ngModelChange)="save()">Equipment: checkout and check-in receipts, and reminders to return it</label>
      <label class="check"><input type="checkbox" [(ngModel)]="p.messages" (ngModelChange)="save()">Messages: messages you haven't seen yet, listed in reminders</label>
    </div>
  }`,
})
export class EmailPreferences {
  private api = inject(Api);
  prefs = signal<Prefs | null>(null);
  err = signal(''); ok = signal('');

  async ngOnInit() {
    try { this.prefs.set(await this.api.get<Prefs>('/api/users/me/email-preferences')); } catch (e) { this.err.set(errorText(e)); }
  }

  async save() {
    this.err.set(''); this.ok.set('');
    try { await this.api.put('/api/users/me/email-preferences', this.prefs()); this.ok.set('Saved.'); }
    catch (e) { this.err.set(errorText(e)); }
  }
}
