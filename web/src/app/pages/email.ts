import { Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { DomSanitizer, SafeHtml } from '@angular/platform-browser';
import { Api, errorText } from '../core/api';
import { Auth } from '../core/auth';
import { LookupService } from '../core/lookups';
import { flip, hasFlag, userTypeLabels, userTypeOptions } from '../core/enums';
import { MarkdownEditor } from '../shared/markdown';

/**
 * Sent email: your own, newest first; a Youth Protection Officer can switch to every member's. Opening one shows it as
 * it went out (the stored HTML) with every recipient. Nothing here can be changed or removed.
 */
@Component({
  selector: 'app-sent-emails',
  imports: [FormsModule, DatePipe],
  template: `
  @if (err()) { <div class="error">{{ err() }}</div> }
  <div class="row" style="align-items:center;gap:1rem;flex-wrap:wrap;margin-bottom:.8rem">
    <input type="search" placeholder="Search subject, message, sender or recipient" [(ngModel)]="q" (ngModelChange)="search()" style="flex:1 1 280px">
    @if (auth.isYpo()) {
      <label class="check" style="flex:0 0 auto"><input type="checkbox" [(ngModel)]="all" (ngModelChange)="load()">Everyone's email (Youth Protection)</label>
    }
  </div>
  <div class="row" style="align-items:flex-start;gap:1.5rem;flex-wrap:wrap">
    <div style="flex:1 1 380px;min-width:0">
      <div class="table-wrap"><table>
        <tr><th>Sent</th>@if (all) { <th>From</th> }<th>Subject</th><th>To</th></tr>
        @for (m of items(); track m.id) {
          <tr (click)="open(m.id)" style="cursor:pointer" [style.background]="selected()?.id === m.id ? 'var(--bg)' : null">
            <td class="small" style="white-space:nowrap">{{ m.sentAt | date: 'MMM d, y, h:mm a' }}</td>
            @if (all) { <td>{{ m.sender }}</td> }
            <td><a href="" (click)="$event.preventDefault()">{{ m.subject }}</a></td>
            <td class="small">{{ m.audience }}<div class="muted">{{ m.recipientCount }} {{ m.recipientCount === 1 ? 'address' : 'addresses' }}</div></td>
          </tr>
        } @empty { <tr><td [attr.colspan]="all ? 4 : 3" class="muted">{{ loading() ? 'Loading…' : 'No email sent yet.' }}</td></tr> }
      </table></div>
      @if (items().length < total()) {
        <button class="secondary small" style="margin-top:.6rem" (click)="more()" [disabled]="loading()">Show more ({{ total() - items().length }} older)</button>
      }
    </div>

    @if (selected(); as s) {
      <div class="card" style="flex:1 1 460px;min-width:0">
        <h2 style="margin-top:0">{{ s.subject }}</h2>
        <p class="small" style="margin:.2rem 0">
          <strong>From:</strong> {{ s.sender }} &middot; {{ s.sentAt | date: 'EEEE, MMM d, y, h:mm a' }}<br>
          <strong>To:</strong> {{ s.audience }} ({{ s.recipientCount }} {{ s.recipientCount === 1 ? 'address' : 'addresses' }})
        </p>
        <details style="margin:.4rem 0 .8rem">
          <summary class="small">Every recipient</summary>
          <ul class="small" style="max-height:220px;overflow:auto;margin:.4rem 0">@for (r of s.recipients; track r) { <li>{{ r }}</li> }</ul>
        </details>
        <!-- The email exactly as it went out. Fully sandboxed: nothing in it runs. -->
        <iframe title="Sent email" sandbox="" [srcdoc]="html()"
          style="width:100%;height:600px;border:1px solid var(--line);border-radius:8px;background:#fff"></iframe>
        <details style="margin-top:.6rem"><summary class="small">Message as written (Markdown)</summary>
          <pre class="small" style="white-space:pre-wrap">{{ s.body }}</pre></details>
      </div>
    }
  </div>`,
})
export class SentEmails {
  private api = inject(Api);
  private sanitizer = inject(DomSanitizer);
  readonly auth = inject(Auth);
  q = ''; all = false;
  items = signal<any[]>([]); total = signal(0); loading = signal(false); err = signal('');
  selected = signal<any | null>(null);
  html = signal<SafeHtml>('');
  private timer?: ReturnType<typeof setTimeout>;

  ngOnInit() { this.load(); }
  ngOnDestroy() { clearTimeout(this.timer); }

  search() { clearTimeout(this.timer); this.timer = setTimeout(() => this.load(), 300); }

  async load(append = false) {
    this.loading.set(true); this.err.set('');
    try {
      const r = await this.api.get('/api/email/sent', { all: this.all || null, q: this.q.trim() || null, skip: append ? this.items().length : 0 });
      this.items.set(append ? [...this.items(), ...r.items] : r.items); this.total.set(r.total);
      if (!append) this.selected.set(null);
    } catch (e) { this.err.set(errorText(e)); }
    finally { this.loading.set(false); }
  }

  more() { this.load(true); }

  async open(id: number) {
    try {
      const s = await this.api.get(`/api/email/sent/${id}`);
      // Stored as the server rendered it (message escaped); the frame is fully sandboxed.
      this.html.set(this.sanitizer.bypassSecurityTrustHtml(s.html));
      this.selected.set(s);
    } catch (e) { this.err.set(errorText(e)); }
  }
}

/**
 * Email members: write a subject and message (Markdown); it goes out in the unit's email template (logo and name on top, Youth
 * Protection footer, unit colors) to the whole unit, a patrol or den, chosen member types, a channel you're in, or members
 * chosen by name. Scouts' guardians are
 * always copied; in a pack, Cub Scouts' email goes to their parents. The Sent tab lists the email you've sent; a Youth
 * Protection Officer can also see every member's.
 */
@Component({
  imports: [FormsModule, MarkdownEditor, SentEmails],
  template: `
  <h1>Email members</h1>
  @if (!allowed() && !auth.isYpo()) {
    <div class="error">Only User Managers, Content Writers and Event Managers can email members.</div>
  } @else {
  <div class="tabs">
    @if (allowed()) { <button [class.active]="tab() === 'write'" (click)="openTab('write')">Write</button> }
    <button [class.active]="tab() === 'sent'" (click)="openTab('sent')">Sent</button>
  </div>
  @if (tab() === 'sent') { <app-sent-emails /> } @else {
  @if (err()) { <div class="error">{{ err() }}</div> }
  @if (msg()) { <div class="ok">{{ msg() }}</div> }
  <div class="row" style="align-items:flex-start;gap:1.5rem;flex-wrap:wrap">
    <form class="card" style="flex:1 1 360px" (ngSubmit)="send()">
      <fieldset style="border:0;padding:0;margin:0 0 1rem">
        <legend class="muted small">Send to</legend>
        <label class="check"><input type="radio" name="target" value="unit" [(ngModel)]="m.target" (ngModelChange)="changed()">The whole unit</label>
        <label class="check"><input type="radio" name="target" value="group" [(ngModel)]="m.target" (ngModelChange)="changed()"
          [disabled]="!groups().length">A {{ groupWord().toLowerCase() }}@if (!groups().length) { <span class="muted small">&nbsp;(none set up)</span> }</label>
        @if (m.target === 'group') {
          <select name="group" [(ngModel)]="m.groupId" (ngModelChange)="changed()" style="margin:0 0 .5rem 1.6rem;max-width:20rem">
            <option [ngValue]="null" disabled>Choose a {{ groupWord().toLowerCase() }}…</option>
            @for (g of groups(); track g.id) { <option [ngValue]="g.id">{{ g.name }}</option> }
          </select>
        }
        <label class="check"><input type="radio" name="target" value="types" [(ngModel)]="m.target" (ngModelChange)="changed()">Member types</label>
        @if (m.target === 'types') {
          <div style="margin-left:1.6rem">
            @for (o of types; track o.value) {
              <label class="check" style="display:inline-flex;margin-right:1rem">
                <input type="checkbox" [checked]="hasFlag(m.userTypes, o.value)" (change)="m.userTypes = flip(m.userTypes, o.value); changed()">{{ o.plural }}</label>
            }
          </div>
        }
        <label class="check"><input type="radio" name="target" value="channel" [(ngModel)]="m.target" (ngModelChange)="changed()"
          [disabled]="!channels().length">A channel@if (!channels().length) { <span class="muted small">&nbsp;(you're not in any)</span> }</label>
        @if (m.target === 'channel') {
          <select name="channel" [(ngModel)]="m.channelId" (ngModelChange)="changed()" style="margin:0 0 .5rem 1.6rem;max-width:20rem">
            <option [ngValue]="null" disabled>Choose a channel…</option>
            @for (c of channels(); track c.id) { <option [ngValue]="c.id">{{ c.name }} ({{ c.members }} {{ c.members === 1 ? 'member' : 'members' }})</option> }
          </select>
        }
        <label class="check"><input type="radio" name="target" value="people" [(ngModel)]="m.target" (ngModelChange)="changed(); loadPeople()">Choose members</label>
        @if (m.target === 'people') {
          <div class="people-pick">
            @if (chosen().length) {
              <div class="chips">
                @for (p of chosen(); track p.id) {
                  <span class="chip">{{ p.displayName }}<button type="button" (click)="unpick(p.id)" [attr.aria-label]="'Remove ' + p.displayName" title="Remove">×</button></span>
                }
                <button type="button" class="link small" (click)="clearPeople()">Clear all</button>
              </div>
            }
            <input type="search" name="who" [ngModel]="who()" (ngModelChange)="who.set($event)" (keydown.enter)="$event.preventDefault(); pickFirst()"
              placeholder="Type a name to add someone" aria-label="Add a member by name" autocomplete="off">
            @if (who().trim()) {
              <ul class="people-results">
                @for (p of whoMatches(); track p.id) {
                  <li><button type="button" (click)="pick(p.id)">{{ p.displayName }} <span class="muted small">{{ p.unit || typeLabels[p.userType] }}</span></button></li>
                } @empty { <li class="muted small" style="padding:.4rem .6rem">No one else by that name.</li> }
              </ul>
            }
          </div>
        }
      </fieldset>

      <label>Subject * <input name="subject" [(ngModel)]="m.subject" (ngModelChange)="changed()" maxlength="200" required></label>
      <label>Message *</label>
      <app-markdown-editor name="body" [(value)]="m.body" (valueChange)="changed(true)" minHeight="240px" [rows]="12"
        placeholder="Write your message. A blank line starts a new paragraph." />
      <label class="check"><input type="checkbox" name="copy" [(ngModel)]="m.copyMe" (ngModelChange)="changed()">Send me a copy</label>

      <p class="small muted">
        @if (preview(); as p) {
          <strong>{{ p.audience }}</strong>: goes to <strong>{{ p.recipients }}</strong> {{ p.recipients === 1 ? 'address' : 'addresses' }}
          ({{ p.members }} {{ p.members === 1 ? 'member' : 'members' }}@if (p.guardians) {, {{ p.guardians }} {{ p.guardians === 1 ? 'guardian' : 'guardians' }} copied}).
          @if (p.youthLeftOut) { Cub Scouts aren't emailed directly: their parents and guardians get it. }
        }
        The unit's logo and name are added at the top, and the Youth Protection notice at the bottom.
        Scouts' parents and guardians are always copied.
      </p>
      <button type="submit" [disabled]="busy() || !ready()">Send email</button>
    </form>

    <div style="flex:1 1 420px;min-width:0">
      <div class="muted small" style="margin-bottom:.4rem">Preview: updates as you type</div>
      <!-- Sandboxed without allow-scripts, so nothing in it runs; allow-same-origin lets this page update it in place. -->
      <iframe #frame title="Email preview" sandbox="allow-same-origin"
        style="width:100%;height:680px;border:1px solid var(--line);border-radius:8px;background:#fff"></iframe>
    </div>
  </div>
  }
  }`,
  styles: `
    .people-pick { margin: 0 0 .5rem 1.6rem; max-width: 28rem; }
    .chips { display: flex; flex-wrap: wrap; gap: .3rem; align-items: center; margin-bottom: .4rem; }
    .chip { display: inline-flex; align-items: center; gap: .2rem; background: var(--bg); border: 1px solid var(--line); border-radius: 999px; padding: .1rem .2rem .1rem .6rem; font-size: .9rem; }
    .chip button { background: none; border: 0; color: var(--muted); cursor: pointer; font-size: 1.05rem; line-height: 1; padding: 0 .3rem; }
    .chip button:hover { color: var(--red); }
    button.link { background: none; border: 0; color: var(--link); cursor: pointer; padding: 0 .3rem; text-decoration: underline; }
    .people-results { list-style: none; margin: .2rem 0 0; padding: .2rem 0; border: 1px solid var(--line); border-radius: 8px; background: var(--card); max-height: 260px; overflow: auto; }
    .people-results button { width: 100%; text-align: left; background: none; border: 0; color: var(--ink); padding: .4rem .6rem; cursor: pointer; font: inherit; }
    .people-results button:hover, .people-results button:focus-visible { background: var(--bg); }
  `,
})
export class EmailPage {
  private api = inject(Api);
  readonly auth = inject(Auth);
  private lookups = inject(LookupService);

  readonly types = userTypeOptions;
  readonly hasFlag = hasFlag;
  readonly flip = flip;
  readonly allowed = this.auth.canEmail;
  readonly groups = computed(() => this.lookups.data().units);
  readonly groupWord = this.lookups.groupWord;

  readonly typeLabels = userTypeLabels;
  /** The channels you're in (a Youth Protection Officer: every channel). */
  readonly channels = signal<{ id: number; name: string; members: number }[]>([]);
  /** Members chosen by name, and the name being typed to add another. */
  readonly userIds = signal<number[]>([]);
  readonly who = signal('');
  readonly chosen = computed(() => {
    const byId = new Map(this.lookups.directory().map(p => [p.id, p]));
    return this.userIds().map(id => byId.get(id)).filter(p => !!p);
  });
  /** Names where every word typed starts one of the name's words, leaving out anyone already chosen. */
  readonly whoMatches = computed(() => {
    const words = this.who().trim().toLowerCase().split(/\s+/).filter(Boolean);
    const picked = new Set(this.userIds());
    return this.lookups.directory()
      .filter(p => !picked.has(p.id) && words.every(w => p.displayName.toLowerCase().split(/[\s-]+/).some(n => n.startsWith(w))))
      .slice(0, 10);
  });

  m = { target: 'unit', groupId: null as number | null, channelId: null as number | null, userTypes: 0, subject: '', body: '', copyMe: true };
  /** Members who can't send (a Youth Protection Officer) start on Sent. */
  tab = signal<'write' | 'sent'>(this.auth.canEmail() ? 'write' : 'sent');
  err = signal(''); msg = signal(''); busy = signal(false);
  preview = signal<{ recipients: number; members: number; guardians: number; youthLeftOut: number; audience: string } | null>(null);
  private frame = viewChild<ElementRef<HTMLIFrameElement>>('frame');
  private timer?: ReturnType<typeof setTimeout>;
  /** Numbers each preview request, so a slow, older answer never replaces a newer one. */
  private seq = 0;

  openTab(t: 'write' | 'sent') {
    this.tab.set(t); this.err.set(''); this.msg.set('');
    // The preview frame is new each time Write opens.
    if (t === 'write') setTimeout(() => this.refresh());
  }

  async ngOnInit() {
    if (!this.allowed()) return;
    try { await this.lookups.load(); } catch { /* the den/patrol choice just stays empty */ }
    try { this.channels.set(await this.api.get('/api/email/channels')); } catch { /* the channel choice just stays empty */ }
    this.refresh();
  }

  /** The member directory, the first time members are chosen by name. */
  async loadPeople() {
    if (this.lookups.directory().length) return;
    try { await this.lookups.loadDirectory(); } catch (e) { this.err.set(errorText(e)); }
  }

  pick(id: number) { this.userIds.update(l => l.includes(id) ? l : [...l, id]); this.who.set(''); this.changed(); }
  unpick(id: number) { this.userIds.update(l => l.filter(x => x !== id)); this.changed(); }
  clearPeople() { this.userIds.set([]); this.changed(); }
  /** Enter adds the first name listed. */
  pickFirst() { const p = this.whoMatches()[0]; if (p) this.pick(p.id); }

  ngOnDestroy() { clearTimeout(this.timer); }

  ready() {
    return !!this.m.subject.trim() && !!this.m.body.trim()
      && (this.m.target !== 'group' || this.m.groupId != null) && (this.m.target !== 'types' || this.m.userTypes !== 0)
      && (this.m.target !== 'channel' || this.m.channelId != null) && (this.m.target !== 'people' || this.userIds().length > 0);
  }

  /** Updates the preview (and recipient count) as the form changes: right after a short pause in typing. */
  changed(typing = false) {
    this.msg.set(''); clearTimeout(this.timer);
    this.timer = setTimeout(() => this.refresh(), typing ? 150 : 0);
  }

  private request() {
    return {
      ...this.m, groupId: this.m.target === 'group' ? this.m.groupId : null,
      channelId: this.m.target === 'channel' ? this.m.channelId : null,
      userIds: this.m.target === 'people' ? this.userIds() : null,
    };
  }

  private async refresh() {
    const seq = ++this.seq;
    try {
      const r = await this.api.post('/api/email/preview', this.request());
      if (seq !== this.seq) return;
      this.preview.set(r); this.err.set('');
      this.show(r.html);
    } catch (e) {
      if (seq !== this.seq) return;
      this.preview.set(null);
      // Half-chosen audiences ("choose a patrol") aren't worth an error while the form is being filled in.
      if (this.ready()) this.err.set(errorText(e));
    }
  }

  /**
   * Puts the email (rendered and escaped by the server) in the preview. The first time it writes the whole document;
   * after that it swaps only the body, so the preview doesn't flash or lose its scroll position while typing.
   */
  private show(html: string) {
    const doc = this.frame()?.nativeElement.contentDocument;
    if (!doc) return;
    if (!doc.body?.childElementCount) { doc.open(); doc.write(html); doc.close(); return; }
    const next = new DOMParser().parseFromString(html, 'text/html');
    doc.body.setAttribute('style', next.body.getAttribute('style') ?? '');
    doc.body.innerHTML = next.body.innerHTML;
  }

  async send() {
    const count = this.preview()?.recipients;
    if (!confirm(`Send "${this.m.subject.trim()}" to ${count ?? 'the chosen'} ${count === 1 ? 'address' : 'addresses'}?`)) return;
    this.busy.set(true); this.err.set(''); this.msg.set('');
    try {
      const r = await this.api.post('/api/email/send', this.request());
      this.msg.set(`Email sent to ${r.sent} ${r.sent === 1 ? 'address' : 'addresses'}. It's kept under Sent.`);
      this.m = { ...this.m, subject: '', body: '' };
      this.refresh();
    } catch (e) { this.err.set(errorText(e)); }
    finally { this.busy.set(false); }
  }
}
