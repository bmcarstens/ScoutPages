import { Component, computed, inject, input, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { Router, RouterLink } from '@angular/router';
import { Api, errorText } from '../core/api';
import { Auth } from '../core/auth';
import { AnswerModel, QuestionForm, answerModels, answersToSend, missingRequired } from '../shared/question-form';
import { flagLabels, userTypeLabels } from '../core/enums';
import { MarkdownView, inlineDocIds } from '../shared/markdown';
import { Attachments } from '../shared/attachments';
import { FocusImage } from '../shared/focus-image';
import { CardLink } from '../shared/card-link';
import { isScheduled, scheduleLabel } from '../core/schedule';

@Component({
  imports: [RouterLink, DatePipe, MarkdownView, FocusImage, CardLink],
  template: `
  <div class="between"><h1>{{ tab() === 'pages' ? 'Pages' : 'Posts' }}</h1>
    @if (writer()) {
      @if (tab() === 'pages') { <a class="btn" routerLink="/posts/new" [queryParams]="{ page: 1 }">+ New page</a> }
      @else { <a class="btn" routerLink="/posts/new">+ New post</a> }
    }</div>
  @if (writer()) {
    <nav class="tabs">
      <a href="" [class.active]="tab() === 'posts'" (click)="$event.preventDefault(); show('posts')">Posts</a>
      <a href="" [class.active]="tab() === 'pages'" (click)="$event.preventDefault(); show('pages')">Pages</a>
    </nav>
  }
  @if (tab() === 'pages') {
    <p class="small muted">Pages with an address are listed in the menu under the unit's name (top left); a page without one is shown at the top of the home page.</p>
  }
  @for (p of shown(); track p.id) {
    <div class="card" [cardLink]="['/posts', p.id]" [class.draft]="p.isPublished === false" [class.scheduled]="scheduled(p)">
      <div class="between">
        <a [routerLink]="['/posts', p.id]"><strong>{{ p.title }}</strong></a>
        <span class="badges">@if (p.isPublished === false) { <span class="badge draft-badge">DRAFT</span> }
          @if (scheduled(p)) { <span class="badge scheduled-badge">{{ scheduleLabel(p) }}</span> }
          @if (p.isPage) { <span class="badge" title="Only Content Writers see pages in this list">{{ p.pageSlug ? 'Page: /pages/' + p.pageSlug : 'Home page content' }}</span> }
          <span class="badge" [title]="'Audience: ' + aud(p.audience)">For {{ aud(p.audience) }}</span>
          @if (p.isPublic) { <span class="badge" title="Public: visitors who aren't signed in see it too" aria-label="Public">📢</span> }
          @if (p.canEdit && !writer()) { <span class="badge green" title="A Content Writer made you an editor of this post">You can edit</span> }
          @if (p.hasQuestions) { <span class="badge" [class.green]="p.read" [class.amber]="!p.read">{{ p.read ? 'Answered' : 'Please answer' }}</span> }
          @else if (p.readRsvpRequired) { <span class="badge" [class.green]="p.read" [class.amber]="!p.read">{{ p.read ? 'Read' : 'Please read' }}</span> }</span>
      </div>
      <div class="small muted">{{ p.createdAt | date: 'mediumDate' }} · {{ p.author }}</div>
      <div class="focus-wrap">
        @if (p.focusDocumentId) { <app-focus-image [docId]="p.focusDocumentId" [alt]="p.title" [compact]="true" [clickable]="false" /> }
        <div style="max-height:6em;overflow:hidden"><app-markdown [text]="p.description" /></div>
      </div>
    </div>
  } @empty { <p class="muted">{{ tab() === 'pages' ? 'No pages.' : 'No posts.' }}</p> }`,
})
export class PostsPage {
  scheduled = isScheduled; scheduleLabel = scheduleLabel;
  auth = inject(Auth);
  private api = inject(Api);
  private router = inject(Router);
  posts = signal<any[]>([]);
  /** ?tab=pages: the Pages tab (Content Writers only; the API leaves pages out for everyone else). */
  tabParam = input<string>(undefined, { alias: 'tab' });
  writer = computed(() => this.auth.has(this.auth.roles.ContentWriter));
  tab = computed(() => this.writer() && this.tabParam() === 'pages' ? 'pages' : 'posts');
  /** Pages are on their own tab for Content Writers; a page's editors find it with the posts. */
  shown = computed(() => this.writer() ? this.posts().filter(p => !!p.isPage === (this.tab() === 'pages')) : this.posts());
  aud = (v: number) => flagLabels(v, userTypeLabels);
  async ngOnInit() { this.posts.set(await this.api.get('/api/posts')); }
  show(tab: 'posts' | 'pages') { this.router.navigate([], { queryParams: { tab: tab === 'pages' ? 'pages' : null }, replaceUrl: true }); }
}

@Component({
  imports: [RouterLink, DatePipe, MarkdownView, Attachments, FocusImage, QuestionForm],
  template: `
  <a routerLink="/posts">← Posts</a>
  @if (err()) { <div class="error">{{ err() }}</div> }
  @if (p(); as p) {
    <div class="card" style="margin-top:.5rem">
      <div class="between"><h1 style="margin:0">{{ p.title }}</h1>
        @if (p.canEdit) { <a class="btn secondary small" [routerLink]="['/posts', p.id, 'edit']">Edit</a> }</div>
      <div class="small muted">{{ p.createdAt | date: 'medium' }} · {{ p.author }}</div>
      @if (p.isPublished === false) { <div class="warn small">Draft: only Content Writers and the post's editors can see this post.</div> }
      @if (scheduled(p)) { <div class="warn small scheduled-note">Published, but not visible to members yet ({{ scheduleLabel(p) }}). Only Content Writers can see it now.</div> }
      @if (p.isPage) {
        <div class="small muted">{{ p.pageSlug ? 'A page at ' : 'A page shown on ' }}<a [routerLink]="p.pageSlug ? ['/pages', p.pageSlug] : ['/']">{{ p.pageSlug ? '/pages/' + p.pageSlug : 'the home page' }}</a></div>
      }
      <div class="badges" style="margin-top:.3rem"><span class="badge">For {{ aud(p.audience) }}</span> @if (p.isPublic) { <span class="badge" title="Public: visitors who aren't signed in see it too" aria-label="Public">📢</span> }</div>
      <div class="focus-wrap" style="margin:1rem 0">
        @if (p.focusDocumentId) { <app-focus-image [docId]="p.focusDocumentId" [alt]="p.title" /> }
        <app-markdown [text]="p.description" />
      </div>
      <app-attachments [docs]="withoutFocus(p)" />
      @if (myQuestions(p).length) {
        <div class="card" style="margin-top:1rem;background:#faf8f3">
          <h2 style="margin-top:0">Questions</h2>
          @if (p.respondedAt) { <div class="ok small">You answered on {{ p.respondedAt | date: 'medium' }}. You can change your answers and save again.</div> }
          @if (p.isPublished === false) { <p class="small muted">This is a draft: members can answer once it's published.</p> }
          <app-question-form [questions]="p.questions" [answers]="answers" [userType]="auth.me()?.userType ?? null" />
          @if (answerErr()) { <div class="error">{{ answerErr() }}</div> }
          @if (p.isPublished !== false) {
            <button (click)="submitAnswers()" [disabled]="busy()">{{ p.respondedAt ? 'Update my answers' : 'Submit answers' }}</button>
          }
        </div>
      } @else if (p.readRsvpRequired) {
        <div style="margin-top:1rem">
          @if (p.read) { <span class="ok">You confirmed reading this on {{ p.readAt | date: 'medium' }}.</span> }
          @else { <button (click)="markRead()">I have read this</button> }
        </div>
      }
      @if (auth.has(auth.roles.ContentWriter) && p.questions.length) {
        <div class="actions" style="margin-top:1rem">
          <button class="secondary" (click)="toggleResponses()">{{ responses() ? 'Hide responses' : 'View responses' }}</button>
          <button class="secondary" (click)="api.download('/api/posts/' + p.id + '/responses?format=csv')">Download responses</button>
        </div>
      }
    </div>
    @if (responses(); as r) {
      <div class="card">
        <h2 style="margin-top:0">Responses ({{ r.rows.length }})</h2>
        <div class="table-wrap"><table>
          <tr><th>Name</th><th>Answered</th>@for (q of r.questions; track q.id) { <th>{{ q.text }}</th> }</tr>
          @for (row of r.rows; track row.userId) {
            <tr><td>{{ row.displayName }}</td><td class="small">{{ row.submittedAt | date: 'short' }}</td>
              @for (a of row.answers; track $index) { <td>{{ a }}</td> }</tr>
          } @empty { <tr><td [attr.colspan]="r.questions.length + 2" class="muted">No responses yet.</td></tr> }
        </table></div>
        @if (r.notAnswered.length) {
          <h3 class="group-heading">Not answered yet ({{ r.notAnswered.length }})</h3>
          <div class="small">@for (x of r.notAnswered; track x.id) { {{ x.displayName }}{{ $last ? '' : ', ' }} }</div>
        }
      </div>
    }
    @if (rsvps(); as r) {
      <div class="grid">
        <div class="card"><h2 style="margin-top:0">Read ({{ r.read.length }})</h2>@for (x of r.read; track x.userId) { <div>{{ x.displayName }} <span class="muted small">{{ x.rsvpAt | date: 'short' }}</span></div> }</div>
        <div class="card"><h2 style="margin-top:0">Not yet ({{ r.notRead.length }})</h2>@for (x of r.notRead; track x.id) { <div>{{ x.displayName }}</div> }</div>
      </div>
    }
  }`,
})
export class PostDetailPage {
  scheduled = isScheduled; scheduleLabel = scheduleLabel;
  aud = (v: number) => flagLabels(v, userTypeLabels);
  /** The focus image is shown above the text, so it isn't repeated in the attachment list. */
  withoutFocus = (p: any) => { const inline = inlineDocIds(p.description); return p.documents.filter((d: any) => d.id !== p.focusDocumentId && !inline.has(d.id)); };
  auth = inject(Auth);
  api = inject(Api);
  id = input.required<string>();
  p = signal<any>(null);
  rsvps = signal<any>(null);
  err = signal('');
  answers: Record<number, AnswerModel> = {};
  /** The post's questions asked of your member type. */
  myQuestions = (p: any) => p.questions.filter((q: any) => q.forMe !== false);
  answerErr = signal(''); busy = signal(false);
  responses = signal<any>(null);
  async load() {
    const p = await this.api.get(`/api/posts/${this.id()}`);
    this.answers = answerModels(p.questions, p.myAnswers);
    this.p.set(p);
  }
  async ngOnInit() {
    try { await this.load(); } catch (e) { this.err.set(errorText(e)); }
    const p = this.p();
    if (this.auth.has(this.auth.roles.ContentWriter) && p?.readRsvpRequired && !p.questions.length) this.rsvps.set(await this.api.get(`/api/posts/${this.id()}/rsvps`));
  }
  /** Saves your answers; answering marks the post read for you. */
  async submitAnswers() {
    const missing = missingRequired(this.p().questions, this.answers, this.auth.me()?.userType);
    if (missing.length) { this.answerErr.set(`Please answer: ${missing.map(q => q.text).join(', ')}.`); return; }
    this.answerErr.set(''); this.busy.set(true);
    try {
      await this.api.post(`/api/posts/${this.id()}/responses`, { answers: answersToSend(this.answers, this.p().questions, this.auth.me()?.userType) });
      await this.load();
      if (this.responses()) this.responses.set(await this.api.get(`/api/posts/${this.id()}/responses`));
    } catch (e) { this.answerErr.set(errorText(e)); }
    finally { this.busy.set(false); }
  }
  async toggleResponses() {
    if (this.responses()) { this.responses.set(null); return; }
    try { this.responses.set(await this.api.get(`/api/posts/${this.id()}/responses`)); } catch (e) { this.err.set(errorText(e)); }
  }
  async markRead() { await this.api.post(`/api/posts/${this.id()}/rsvp`); this.p.set(await this.api.get(`/api/posts/${this.id()}`)); }
}
