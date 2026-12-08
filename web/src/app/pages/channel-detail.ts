import { Component, ElementRef, computed, inject, input, signal, viewChild } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { Api, errorText } from '../core/api';
import { Auth } from '../core/auth';
import { LookupService } from '../core/lookups';
import { Messaging } from '../core/messaging';
import { userTypeLabels, userTypeOptions } from '../core/enums';
import { acceptDocuments, acceptImages } from '../core/files';
import { MarkdownEditor, MarkdownView } from '../shared/markdown';
import { Attachments } from '../shared/attachments';
import { PhotoTile } from '../shared/photo-tile';

/** Escapes a name for use in a regular expression. */
const escapeRe = (s: string) => s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');

@Component({
  imports: [RouterLink, FormsModule, DatePipe, MarkdownView, MarkdownEditor, Attachments, PhotoTile],
  template: `
  <a routerLink="/channels">← Messages</a>
  @if (c(); as c) {
    <div class="between">
      @if (renaming()) {
        <form class="row" style="align-items:center;margin:.3rem 0;flex:1 1 auto" (ngSubmit)="rename()">
          <input name="n" [(ngModel)]="newName" maxlength="200" aria-label="Channel name" style="flex:1 1 auto" required>
          <button type="submit" style="flex:0 0 auto">Save</button>
          <button type="button" class="secondary" style="flex:0 0 auto" (click)="renaming.set(false)">Cancel</button>
        </form>
      } @else {
        <h1 style="margin:.3rem 0">{{ c.name }}
          @if (c.canRename) { <button class="small secondary" style="vertical-align:middle" title="Rename this channel" (click)="startRename()">Rename</button> }</h1>
      }
      <div class="actions">
        @if (c.isMember) { <button class="small secondary" (click)="favorite()">{{ c.isFavorite ? '★ Favorite' : '☆ Add to favorites' }}</button> }
        <button class="small secondary" (click)="showMembers.set(!showMembers())">Members ({{ c.members.length }})</button>
        @if (c.canDelete) { <button class="small danger" (click)="deleteChannel()">Delete</button> }
      </div>
    </div>
    @if (c.groups.length) {
      <div class="small muted">Everyone in: {{ groupNames() }}</div>
    }
    @if (c.isDisabled) { <div class="error">This channel is disabled until another adult leader (Unit or External Registered Leader) is added. Any member or the Youth Protection Officer can add one.</div> }
    @if (!c.isMember) { <div class="warn">Youth Protection oversight view: you can read and add members, but you aren't a member.</div> }
    @if (err()) { <div class="error">{{ err() }}</div> }
    @if (showMembers()) {
      <div class="card">
        @if (c.groups.length || c.canManageGroups) {
          <h3 style="margin-top:0">Dens, patrols and member types</h3>
          <p class="small muted">Everyone in these groups is in the channel, and members who join a group later join it too.
            Only Youth Protection Officers add or remove groups{{ c.groups.length ? ', and only they can delete this channel' : '' }}.</p>
          @for (g of c.groups; track g.id) {
            <div class="between admin-row"><span>{{ g.label }}</span>
              @if (c.canManageGroups) { <button class="small secondary" (click)="removeGroup(g)">Remove</button> }</div>
          }
          @if (c.canManageGroups) {
            <div class="row" style="margin:.4rem 0 .8rem;align-items:end">
              <label>Add a group
                <select [(ngModel)]="groupKey"><option [ngValue]="null">Choose…</option>
                  <optgroup label="Member types">
                    @for (o of typeOptions; track o.value) { <option [ngValue]="'t' + o.value">{{ o.label }} (all)</option> }
                  </optgroup>
                  @if (lookups.data().units.length) {
                    <optgroup label="Dens and patrols">
                      @for (u of lookups.data().units; track u.id) { <option [ngValue]="'u' + u.id">{{ u.name }}</option> }
                    </optgroup>
                  }
                </select></label>
              <button style="flex:0 0 auto" (click)="addGroup()" [disabled]="!groupKey">Add</button>
            </div>
          }
          <h3>Members</h3>
        }
        @for (m of c.members; track m.userId) {
          <div><a [routerLink]="['/people', m.userId]">{{ m.displayName }}</a> <span class="muted small">{{ types[m.userType] }}{{ m.active ? '' : ' · inactive' }}{{ m.countsAsLeader ? ' · adult leader' : '' }}{{ m.viaGroup ? ' · through a group' : '' }}
              · {{ m.lastReadAt ? 'last seen ' + (m.lastReadAt | date: 'short') : 'not opened yet' }}</span>
            @if (!m.viaGroup && (m.userId === auth.me()?.id || c.canRemoveMembers)) { <a href="" class="small" (click)="$event.preventDefault(); remove(m)">{{ m.userId === auth.me()?.id ? 'leave' : 'remove' }}</a> }</div>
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
          <div class="msg" [class.mine]="m.userId === auth.me()?.id" [class.mentions-me]="mentionsMe(m)">
            <div class="small muted"><a [routerLink]="['/people', m.userId]" style="color:inherit">{{ m.displayName }}</a> · {{ m.sentAt | date: 'short' }}
              @if (m.editedAt && !m.removedAt) {
                @if (canSeeHistory(m)) { · <a href="" style="color:inherit" title="Show earlier versions" (click)="$event.preventDefault(); toggleHistory(m)">edited</a> }
                @else { · <span [title]="'Edited ' + (m.editedAt | date: 'short')">edited</span> }
              }
              @if (!m.removedAt && editingId() !== m.id) {
                @if (c.canPost) { · <a href="" style="color:inherit" title="Reply, quoting this message" (click)="$event.preventDefault(); reply(m)">reply</a> }
                @if (m.userId === auth.me()?.id && c.canPost) { · <a href="" style="color:inherit" (click)="$event.preventDefault(); startEdit(m)">edit</a> }
                @if (m.userId === auth.me()?.id && c.isMember || c.isYpo) { · <a href="" style="color:inherit" (click)="$event.preventDefault(); removeMessage(m)">delete</a> }
              }</div>
            @if (editingId() === m.id) {
              <div class="bubble">
                <app-markdown-editor name="edit" [(value)]="editText" [compact]="true" [rows]="2" (send)="saveEdit(m)" />
                <div class="actions" style="margin-top:.3rem">
                  <button class="small" (click)="saveEdit(m)" [disabled]="busy()">Save</button>
                  <button class="small secondary" (click)="editingId.set(null)">Cancel</button>
                </div>
              </div>
            } @else if (m.removedAt) {
              <div class="bubble removed">
                <em class="muted">Message deleted{{ m.removedBy && m.removedBy !== m.displayName ? ' by ' + m.removedBy : '' }}.</em>
                @if (c.isYpo && (m.message || m.photos.length || m.documents.length)) {
                  <div class="small muted" style="margin-top:.3rem">Kept for youth protection (only Youth Protection Officers see this):</div>
                  @if (m.message) { <app-markdown [text]="m.message" /> }
                  @for (p of m.photos; track p) { @if (urls()[p]) { <app-photo [docId]="p" [src]="urls()[p]" /> } }
                  <app-attachments [docs]="m.documents" />
                }
              </div>
            } @else {
              <div class="bubble">@if (m.message) { <app-markdown [text]="highlight(m.message)" /> }
                @for (p of m.photos; track p) { @if (urls()[p]) { <app-photo [docId]="p" [src]="urls()[p]" /> } }
                <app-attachments [docs]="m.documents" />
              </div>
            }
            @if (history()[m.id]; as h) {
              <div class="small muted history">
                @for (v of h; track $index) { <div>Before {{ $index === 0 ? 'the last edit' : 'an earlier edit' }} ({{ v.editedAt | date: 'short' }}): {{ v.previousMessage || '(no text)' }}</div> }
              </div>
            }
          </div>
        } @empty { <p class="muted">No messages yet.</p> }
      </div>
      @if (c.canPost) {
        @if (suggestions().length) {
          <div class="mention-picker" role="listbox" aria-label="Mention a member">
            @for (u of suggestions(); track u.userId) {
              <button type="button" class="small secondary" (click)="mention(u)">&#64;{{ u.displayName }}</button>
            }
          </div>
        } @else if (noMentionMatch()) {
          <div class="small muted" style="margin-top:.4rem">Only people in this channel can be &#64;mentioned, and nobody here matches "{{ mentionTyped() }}".</div>
        }
        <div class="row" style="margin-top:.5rem;align-items:end">
          <app-markdown-editor #composer style="flex:5 1 260px" name="t" [value]="text()" (valueChange)="text.set($event)" [compact]="true" [rows]="2"
            placeholder="Type a message (Enter sends, Shift+Enter for a new line, @ to mention someone)" (send)="send()" />
          <label class="btn secondary small" style="flex:0 0 auto;margin:0" title="Photos">📷<input type="file" [accept]="acceptImgs" hidden multiple (change)="photos = $any($event.target).files"></label>
          <label class="btn secondary small" style="flex:0 0 auto;margin:0" title="Documents">📎<input type="file" [accept]="acceptDocs" hidden multiple (change)="files = $any($event.target).files"></label>
          <button type="button" style="flex:0 0 auto" [disabled]="busy()" (click)="send()">Send</button>
        </div>
        @if (photos?.length || files?.length) { <div class="small muted">{{ (photos?.length ?? 0) + (files?.length ?? 0) }} attachment(s) ready</div> }
      }
    </div>
  }`,
  styles: `
    .mention-picker { display: flex; flex-wrap: wrap; gap: .3rem; margin-top: .4rem; }
    .msg.mentions-me .bubble { box-shadow: inset 3px 0 0 var(--red); }
    .bubble.removed { opacity: .8; }
    .history { margin: .2rem 0 0 .4rem; border-left: 2px solid var(--line); padding-left: .5rem; }
  `,
})
export class ChannelDetailPage {
  api = inject(Api);
  auth = inject(Auth);
  private messaging = inject(Messaging);
  lookups = inject(LookupService);
  private router = inject(Router);
  id = input.required<string>();
  c = signal<any>(null);
  messages = signal<any[]>([]);
  urls = signal<Record<number, string>>({});
  showMembers = signal(false);
  renaming = signal(false);
  editingId = signal<number | null>(null);
  history = signal<Record<number, { previousMessage: string; editedAt: string }[]>>({});
  err = signal(''); busy = signal(false);
  text = signal('');
  newName = ''; editText = ''; addId: number | null = null; groupKey: string | null = null; photos?: FileList; files?: FileList;
  types = userTypeLabels;
  typeOptions = userTypeOptions;
  acceptDocs = acceptDocuments; acceptImgs = acceptImages;
  scroller = viewChild<ElementRef<HTMLDivElement>>('scroller');
  composer = viewChild<MarkdownEditor>('composer');
  private subs: Subscription[] = [];
  isYpo = () => this.auth.has(this.auth.roles.YouthProtectionOfficer);
  candidates = () => this.lookups.directory().filter(u => !this.c()?.members.some((m: any) => m.userId === u.id));
  groupNames = () => (this.c()?.groups ?? []).map((g: any) => g.label).join(', ');

  /** Other members whose name matches what's typed after the last "@" (at the end of the message). */
  /** Who can be @mentioned: the channel's other active members (not oversight viewers or anyone outside it). */
  private mentionable = computed(() => (this.c()?.members ?? []).filter((u: any) => u.active && u.userId !== this.auth.me()?.id));
  /** What's typed after the last "@" at the end of the message, or null when there's none. */
  mentionTyped = computed(() => /(?:^|\s)@([^@\n]{0,40})$/.exec(this.text())?.[1] ?? null);
  suggestions = computed(() => {
    const t = this.mentionTyped();
    if (t === null) return [];
    const typed = t.toLowerCase();
    return this.mentionable()
      .filter((u: any) => u.displayName.toLowerCase().startsWith(typed) && u.displayName.toLowerCase() !== typed)
      .slice(0, 8);
  });
  /** Something's typed after "@" that isn't (the start of) a channel member's name. */
  noMentionMatch = computed(() => {
    const t = this.mentionTyped()?.trim().toLowerCase();
    return !!t && !this.mentionable().some((u: any) => u.displayName.toLowerCase().startsWith(t)
      || t.startsWith(u.displayName.toLowerCase()));
  });

  async ngOnInit() {
    const cid = +this.id();
    this.lookups.loadDirectory();
    this.lookups.load();
    this.subs.push(this.messaging.messages$.subscribe(m => {
      if (m.channelId !== cid || this.messages().some(x => x.id === m.id)) return;
      this.messages.update(l => [...l, m]); this.loadPhotos([m]); this.scroll();
      if (document.visibilityState === 'visible') this.messaging.markRead(cid);
    }));
    this.subs.push(this.messaging.events$.subscribe(e => {
      if (e.data?.channelId !== cid || e.type === 'notify') return;
      if (e.type === 'messageUpdated') { this.updated(e.data); return; }
      if (e.type === 'channelRemoved' && (e.data?.deleted || !this.isYpo())) { this.router.navigate(['/channels']); return; }
      this.loadChannel();
    }));
    // Coming back to a hidden tab counts as seeing the channel.
    document.addEventListener('visibilitychange', this.onVisible);
    await this.loadChannel();
    await this.messaging.join(cid);
    await this.loadMessages();
    this.scroll();
    this.messaging.markRead(cid);
  }

  private onVisible = () => { if (document.visibilityState === 'visible') this.messaging.markRead(+this.id()); };

  ngOnDestroy() {
    this.subs.forEach(s => s.unsubscribe());
    document.removeEventListener('visibilitychange', this.onVisible);
    this.messaging.leave(+this.id());
  }

  private async loadMessages() {
    const msgs = await this.api.get(`/api/channels/${this.id()}/messages`);
    this.messages.set(msgs); this.loadPhotos(msgs);
  }

  /** An edited or deleted message: Youth Protection Officers reload it (they still see what a deleted one said). */
  private updated(m: any) {
    if (m.removedAt && this.isYpo()) { this.loadMessages(); return; }
    this.messages.update(l => l.map(x => x.id === m.id ? m : x));
    this.history.update(h => { const { [m.id]: _, ...rest } = h; return rest; });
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

  /** Finishes the "@name" being typed with the member's full name. */
  mention(u: { displayName: string }) {
    this.text.set(this.text().replace(/@([^@\n]{0,40})$/, `@${u.displayName} `));
  }

  /** Members @mentioned in a message: "@" followed by their full name. */
  private mentionedIds(text: string): number[] {
    return this.mentionable()
      .filter((u: any) => new RegExp(`(^|\\s)@${escapeRe(u.displayName)}(?![\\w])`, 'i').test(text))
      .map((u: any) => u.userId);
  }

  /** @mentions of members shown in bold. */
  highlight(text: string) {
    const names = (this.c()?.members ?? []).map((u: any) => u.displayName as string).sort((a: string, b: string) => b.length - a.length);
    if (!names.length || !text.includes('@')) return text;
    const re = new RegExp(`(^|\\s)@(${names.map(escapeRe).join('|')})(?![\\w])`, 'gi');
    return text.replace(re, (_, pre, name) => `${pre}**@${name}**`);
  }

  mentionsMe(m: any) {
    const me = this.auth.me();
    return !!me && m.userId !== me.id && !m.removedAt && !!m.message
      && new RegExp(`(^|\\s)@${escapeRe(me.displayName)}(?![\\w])`, 'i').test(m.message);
  }

  async send() {
    const text = this.text();
    if (!text.trim() && !this.photos?.length && !this.files?.length) return;
    this.busy.set(true); this.err.set('');
    try {
      const photoIds = [], docIds = [];
      for (const f of Array.from(this.photos ?? [])) photoIds.push((await this.api.upload('/api/documents', f)).id);
      for (const f of Array.from(this.files ?? [])) docIds.push((await this.api.upload('/api/documents', f, { title: f.name })).id);
      const m = await this.api.post(`/api/channels/${this.id()}/messages`,
        { message: text, photoDocumentIds: photoIds, documentIds: docIds, mentionUserIds: this.mentionedIds(text) });
      if (!this.messages().some(x => x.id === m.id)) { this.messages.update(l => [...l, m]); this.loadPhotos([m]); }
      this.text.set(''); this.photos = undefined; this.files = undefined; this.scroll();
    } catch (e) { this.err.set(errorText(e)); }
    finally { this.busy.set(false); }
  }

  /**
   * Starts a reply: the message quoted (its own quotes left out, so replies don't nest), with who wrote it, above
   * whatever is already being typed.
   */
  reply(m: any) {
    let quoted = (m.message as string).split('\n').filter(l => !/^\s*>/.test(l)).join('\n').trim();
    if (quoted.length > 500) quoted = quoted.slice(0, 500).trimEnd() + '…';
    const lines = [`**${m.displayName}** wrote:`, ...(quoted ? quoted.split('\n') : ['(an attachment)'])].map(l => '> ' + l);
    const current = this.text().trim();
    this.text.set(lines.join('\n') + '\n\n' + (current ? current + ' ' : ''));
    this.composer()?.focusEnd();
  }

  startEdit(m: any) { this.editText = m.message; this.editingId.set(m.id); }

  async saveEdit(m: any) {
    this.busy.set(true); this.err.set('');
    try {
      const updated = await this.api.put(`/api/channels/${this.id()}/messages/${m.id}`,
        { message: this.editText, mentionUserIds: this.mentionedIds(this.editText) });
      this.updated(updated); this.editingId.set(null);
    } catch (e) { this.err.set(errorText(e)); }
    finally { this.busy.set(false); }
  }

  async removeMessage(m: any) {
    const own = m.userId === this.auth.me()?.id;
    if (!confirm(own ? 'Delete this message? Everyone will see that a message was deleted.'
      : `Delete ${m.displayName}'s message? Members will see it was deleted by you; it's kept for youth protection records.`)) return;
    this.err.set('');
    try { await this.api.delete(`/api/channels/${this.id()}/messages/${m.id}`); if (this.isYpo()) await this.loadMessages(); }
    catch (e) { this.err.set(errorText(e)); }
  }

  canSeeHistory(m: any) { return this.c()?.isYpo || m.userId === this.auth.me()?.id; }

  async toggleHistory(m: any) {
    if (this.history()[m.id]) { this.history.update(h => { const { [m.id]: _, ...rest } = h; return rest; }); return; }
    try {
      const h = await this.api.get(`/api/channels/${this.id()}/messages/${m.id}/history`);
      this.history.update(x => ({ ...x, [m.id]: h }));
    } catch (e) { this.err.set(errorText(e)); }
  }

  startRename() { this.newName = this.c()?.name ?? ''; this.renaming.set(true); }

  async rename() {
    this.err.set('');
    try { await this.api.put(`/api/channels/${this.id()}/name`, { name: this.newName }); this.renaming.set(false); await this.loadChannel(); }
    catch (e) { this.err.set(errorText(e)); }
  }

  async addGroup() {
    const key = this.groupKey;
    if (!key) return;
    this.err.set('');
    const body = key.startsWith('u') ? { unitId: +key.slice(1), userType: 0 } : { unitId: null, userType: +key.slice(1) };
    try { await this.api.post(`/api/channels/${this.id()}/groups`, body); this.groupKey = null; await this.loadChannel(); }
    catch (e) { this.err.set(errorText(e)); }
  }

  async removeGroup(g: any) {
    if (!confirm(`Take ${g.label} out of this channel? Members who are only in it through this group leave it.`)) return;
    this.err.set('');
    try { await this.api.delete(`/api/channels/${this.id()}/groups/${g.id}`); await this.loadChannel(); }
    catch (e) { this.err.set(errorText(e)); }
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
