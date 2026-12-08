import { Component, ElementRef, inject, input, signal, viewChild } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { Api, errorText } from '../core/api';
import { Auth } from '../core/auth';
import { LookupService } from '../core/lookups';
import { Messaging } from '../core/messaging';
import { userTypeLabels } from '../core/enums';
import { acceptDocuments, acceptImages } from '../core/files';
import { MarkdownEditor, MarkdownView } from '../shared/markdown';
import { Attachments } from '../shared/attachments';

@Component({
  imports: [RouterLink, FormsModule, DatePipe, MarkdownView, MarkdownEditor, Attachments],
  template: `
  <a routerLink="/channels">← Messages</a>
  @if (c(); as c) {
    <div class="between">
      <h1 style="margin:.3rem 0">{{ c.name }}</h1>
      <div class="actions">
        @if (c.isMember) { <button class="small secondary" (click)="favorite()">{{ c.isFavorite ? '★ Favorite' : '☆ Add to favorites' }}</button> }
        <button class="small secondary" (click)="showMembers.set(!showMembers())">Members ({{ c.members.length }})</button>
        @if (c.canDelete) { <button class="small danger" (click)="deleteChannel()">Delete</button> }
      </div>
    </div>
    @if (c.isDisabled) { <div class="error">This channel is disabled until another adult leader (Unit or External Registered Leader) is added. Any member or the Youth Protection Officer can add one.</div> }
    @if (!c.isMember) { <div class="warn">Youth Protection oversight view: you can read and add members, but you aren't a member.</div> }
    @if (err()) { <div class="error">{{ err() }}</div> }
    @if (showMembers()) {
      <div class="card">
        @for (m of c.members; track m.userId) {
          <div><a [routerLink]="['/people', m.userId]">{{ m.displayName }}</a> <span class="muted small">{{ types[m.userType] }}{{ m.active ? '' : ' · inactive' }}{{ m.countsAsLeader ? ' · adult leader' : '' }}
              · {{ m.lastReadAt ? 'last seen ' + (m.lastReadAt | date: 'short') : 'not opened yet' }}</span>
            @if (m.userId === auth.me()?.id || c.canRemoveMembers) { <a href="" class="small" (click)="$event.preventDefault(); remove(m)">{{ m.userId === auth.me()?.id ? 'leave' : 'remove' }}</a> }</div>
        }
        @if (c.canAddMembers) {
          <div class="row" style="margin-top:.6rem">
            <label>Add member (they'll see the full history)
              <select [(ngModel)]="addId"><option [ngValue]="null">—</option>
                @for (u of candidates(); track u.id) { <option [ngValue]="u.id">{{ u.displayName }} ({{ types[u.userType] }})</option> }
              </select></label>
            <button style="flex:0 0 auto" (click)="add()" [disabled]="!addId">Add</button>
          </div>
        }
      </div>
    }
    <div class="chat">
      <div class="messages" #scroller>
        @for (m of messages(); track m.id) {
          <div class="msg" [class.mine]="m.userId === auth.me()?.id">
            <div class="small muted"><a [routerLink]="['/people', m.userId]" style="color:inherit">{{ m.displayName }}</a> · {{ m.sentAt | date: 'short' }}</div>
            <div class="bubble">@if (m.message) { <app-markdown [text]="m.message" /> }
              @for (p of m.photos; track p) { @if (urls()[p]) { <img [src]="urls()[p]" alt="photo"> } }
              <app-attachments [docs]="m.documents" />
            </div>
          </div>
        } @empty { <p class="muted">No messages yet.</p> }
      </div>
      @if (c.canPost) {
        <div class="row" style="margin-top:.5rem;align-items:end">
          <app-markdown-editor style="flex:5 1 260px" name="t" [(value)]="text" [compact]="true" [rows]="2"
            placeholder="Type a message (Enter sends, Shift+Enter for a new line)" (send)="send()" />
          <label class="btn secondary small" style="flex:0 0 auto;margin:0" title="Photos">📷<input type="file" [accept]="acceptImgs" hidden multiple (change)="photos = $any($event.target).files"></label>
          <label class="btn secondary small" style="flex:0 0 auto;margin:0" title="Documents">📎<input type="file" [accept]="acceptDocs" hidden multiple (change)="files = $any($event.target).files"></label>
          <button type="button" style="flex:0 0 auto" [disabled]="busy()" (click)="send()">Send</button>
        </div>
        @if (photos?.length || files?.length) { <div class="small muted">{{ (photos?.length ?? 0) + (files?.length ?? 0) }} attachment(s) ready</div> }
      }
    </div>
  }`,
})
export class ChannelDetailPage {
  api = inject(Api);
  auth = inject(Auth);
  private messaging = inject(Messaging);
  private lookups = inject(LookupService);
  private router = inject(Router);
  id = input.required<string>();
  c = signal<any>(null);
  messages = signal<any[]>([]);
  urls = signal<Record<number, string>>({});
  showMembers = signal(false);
  err = signal(''); busy = signal(false);
  text = ''; addId: number | null = null; photos?: FileList; files?: FileList;
  types = userTypeLabels;
  acceptDocs = acceptDocuments; acceptImgs = acceptImages;
  scroller = viewChild<ElementRef<HTMLDivElement>>('scroller');
  private subs: Subscription[] = [];
  isYpo = () => this.auth.has(this.auth.roles.YouthProtectionOfficer);
  candidates = () => this.lookups.directory().filter(u => !this.c()?.members.some((m: any) => m.userId === u.id));

  async ngOnInit() {
    const cid = +this.id();
    this.lookups.loadDirectory();
    this.subs.push(this.messaging.messages$.subscribe(m => {
      if (m.channelId !== cid || this.messages().some(x => x.id === m.id)) return;
      this.messages.update(l => [...l, m]); this.loadPhotos([m]); this.scroll();
      if (document.visibilityState === 'visible') this.messaging.markRead(cid);
    }));
    this.subs.push(this.messaging.events$.subscribe(e => {
      if (e.data?.channelId !== cid || e.type === 'notify') return;
      if (e.type === 'channelRemoved' && (e.data?.deleted || !this.isYpo())) { this.router.navigate(['/channels']); return; }
      this.loadChannel();
    }));
    // Coming back to a hidden tab counts as seeing the channel.
    document.addEventListener('visibilitychange', this.onVisible);
    await this.loadChannel();
    await this.messaging.join(cid);
    const msgs = await this.api.get(`/api/channels/${cid}/messages`);
    this.messages.set(msgs); this.loadPhotos(msgs); this.scroll();
    this.messaging.markRead(cid);
  }

  private onVisible = () => { if (document.visibilityState === 'visible') this.messaging.markRead(+this.id()); };

  ngOnDestroy() {
    this.subs.forEach(s => s.unsubscribe());
    document.removeEventListener('visibilitychange', this.onVisible);
    this.messaging.leave(+this.id());
  }

  async favorite() {
    this.err.set('');
    try { await this.api.put(`/api/channels/${this.id()}/favorite`, { favorite: !this.c().isFavorite }); await this.loadChannel(); }
    catch (e) { this.err.set(errorText(e)); }
  }

  async loadChannel() { try { this.c.set(await this.api.get(`/api/channels/${this.id()}`)); } catch (e) { this.err.set(errorText(e)); } }

  loadPhotos(msgs: any[]) {
    for (const m of msgs) for (const p of m.photos)
      if (!this.urls()[p]) this.api.imageUrl(p).then(u => { this.urls.update(x => ({ ...x, [p]: u })); this.scroll(); });
  }

  scroll() { setTimeout(() => { const el = this.scroller()?.nativeElement; if (el) el.scrollTop = el.scrollHeight; }, 30); }

  async send() {
    if (!this.text.trim() && !this.photos?.length && !this.files?.length) return;
    this.busy.set(true); this.err.set('');
    try {
      const photoIds = [], docIds = [];
      for (const f of Array.from(this.photos ?? [])) photoIds.push((await this.api.upload('/api/documents', f)).id);
      for (const f of Array.from(this.files ?? [])) docIds.push((await this.api.upload('/api/documents', f, { title: f.name })).id);
      const m = await this.api.post(`/api/channels/${this.id()}/messages`, { message: this.text, photoDocumentIds: photoIds, documentIds: docIds });
      if (!this.messages().some(x => x.id === m.id)) { this.messages.update(l => [...l, m]); this.loadPhotos([m]); }
      this.text = ''; this.photos = undefined; this.files = undefined; this.scroll();
    } catch (e) { this.err.set(errorText(e)); }
    finally { this.busy.set(false); }
  }

  async add() {
    this.err.set('');
    try { await this.api.post(`/api/channels/${this.id()}/members`, [this.addId]); this.addId = null; await this.loadChannel(); }
    catch (e) { this.err.set(errorText(e)); }
  }

  async deleteChannel() {
    if (!confirm(`Delete "${this.c()?.name}" for everyone? It disappears from every member's list. (Its messages are kept for youth protection records.)`)) return;
    this.err.set('');
    try { await this.api.delete(`/api/channels/${this.id()}`); this.router.navigate(['/channels']); }
    catch (e) { this.err.set(errorText(e)); }
  }

  async remove(m: any) {
    const self = m.userId === this.auth.me()?.id;
    if (!confirm(self ? 'Leave this channel?' : `Remove ${m.displayName} from this channel?`)) return;
    this.err.set('');
    try {
      await this.api.delete(`/api/channels/${this.id()}/members/${m.userId}`);
      if (self && !this.isYpo()) this.router.navigate(['/channels']); else await this.loadChannel();
    }
    catch (e) { this.err.set(errorText(e)); }
  }
}
