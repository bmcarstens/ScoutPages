import { Component, inject, input, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Api, errorText } from '../core/api';
import { Auth } from '../core/auth';
import { EditorsPanel } from '../shared/editors-panel';
import { userTypeOptions } from '../core/enums';
import { MarkdownEditor } from '../shared/markdown';
import { DocumentPicker, PickerDoc } from '../shared/document-picker';
import { QuestionEditor, listChoices } from '../shared/question-editor';
import { flip, hasFlag, UserType } from '../core/enums';
import { toIso, toLocal } from '../core/schedule';

@Component({
  imports: [NgTemplateOutlet, FormsModule, RouterLink, MarkdownEditor, DocumentPicker, QuestionEditor, EditorsPanel],
  template: `
  <form (ngSubmit)="save()">
    <ng-template #saveButtons>
      @if (!manage()) {
        <button type="submit">Save</button>
      } @else if (m.isPublished) {
        <button type="submit">Save</button>
        <button type="button" class="secondary" (click)="saveAs(false)" title="Hide it again from members">Unpublish (back to draft)</button>
      } @else {
        <button type="button" (click)="saveAs(true)">Publish</button>
        <button type="submit" class="secondary">Save draft</button>
      }
    </ng-template>
    <div class="between">
      <h1>{{ id() ? (m.isPage ? 'Edit page' : 'Edit post') : (m.isPage ? 'New page' : 'New post') }}</h1>
      @if (ready()) { <div class="actions"><ng-container *ngTemplateOutlet="saveButtons" /></div> }
    </div>
    @if (err()) { <div class="error">{{ err() }}</div> }
    <div class="card">
      <label>Title * <input name="t" [(ngModel)]="m.title" required></label>
      <label>Description</label>
      <app-markdown-editor name="d" [(value)]="m.description" minHeight="200px"
        [images]="{ attached: docs.attached(), canBrowse: manage(), uploadPublic: manage() && m.isPublic }" (imageAdded)="imageAdded($event)" />
    </div>

    <div class="card">
      @if (youth()) { <p class="small muted" style="margin-top:0">🔒 Only adults change who it's for, when it shows and where.</p> }
      <fieldset class="plain" [disabled]="youth()">
      <div class="edit-grid">
        <section>
          <h3>Who</h3>
          <div class="small muted">Audience (none checked = everyone)</div>
          @for (o of types; track o.value) { <label class="check"><input type="checkbox" [checked]="hasFlag(m.audience, o.value)" (change)="m.audience = flip(m.audience, o.value)">{{ o.label }}</label> }
          <label class="check" style="margin-top:.4rem"><input type="checkbox" name="rr" [(ngModel)]="m.readRsvpRequired">Members must confirm they've read it</label>
        </section>
        @if (manage() || youth()) {
          <section>
            <h3>When</h3>
            <label>Show on (blank = when published) <input type="datetime-local" name="so" [(ngModel)]="m.showOnLocal"></label>
            <label>Hide after (blank = never) <input type="datetime-local" name="ha" [(ngModel)]="m.hideAfterLocal"></label>
            <p class="small muted" style="margin:0">Once published, it's hidden from members and visitors before "show on" and after "hide after";
              Content Writers still see it, marked. The audience email waits for "show on".</p>
          </section>
          <section>
            <h3>Where it shows</h3>
            <label class="check"><input type="checkbox" name="pub" [(ngModel)]="m.isPublic">Public (visible without signing in)</label>
            <label class="check"><input type="checkbox" name="pg" [(ngModel)]="m.isPage">Show as a page (not in the list of posts)</label>
            @if (m.isPage) {
              <label>Page address <span class="row" style="align-items:center;gap:.3rem;margin:0"><span class="muted" style="flex:0 0 auto">/pages/</span>
                <input name="ps" [(ngModel)]="m.pageSlug" maxlength="80" pattern="[a-z0-9-]*" placeholder="about-us"></span></label>
              <p class="small muted" style="margin:0">Lowercase letters, digits and hyphens. Leave it blank to show the page at the top of the home
                page, above events and posts.</p>
            }
          </section>
          @if (manage() && !m.publishedAt) {
            <section>
              <h3>Email</h3>
              @if (m.isPage) { <label class="check"><input type="checkbox" name="n" [(ngModel)]="m.notify">Email the audience when it's published</label> }
              @else { <p class="small muted" style="margin:0">Its audience is emailed when it's published (or on "show on"), unless a System Manager has turned post emails off.</p> }
            </section>
          }
        }
      </div>
      </fieldset>
    </div>

    @if (ready()) {
      <app-question-editor [questions]="m.questions" [locked]="youth()" intro="Optional. Members answer on the post; answering confirms they've read it (instead of the &quot;I have read this&quot; button)." />
    }
    <div class="card">
      <h2 style="margin-top:0">Documents</h2>
      <app-document-picker #docs [(ids)]="m.documentIds" [(focusId)]="m.focusDocumentId" [known]="known()" kind="post" [canPublish]="manage()" />
      @if (m.isPublic) { <p class="small muted">On a public post, all attachments are made public when you save.</p> }
    </div>
    <div class="actions">
      <ng-container *ngTemplateOutlet="saveButtons" />
      <a [routerLink]="['/posts']" [queryParams]="m.isPage ? { tab: 'pages' } : {}">Cancel</a>
    </div>
    @if (!manage()) { <p class="small muted">You're an editor of this {{ m.isPage ? 'page' : 'post' }}: a Content Writer publishes it and decides where it shows.</p> }
    @else if (!m.isPublished) { <p class="small muted">Drafts are only visible to Content Writers and the post's editors.</p> }
    @if (id() && manage()) { <button type="button" class="danger" style="float:right" (click)="remove()">Delete</button> }
  </form>
  @if (id() && manage()) { <div style="margin-top:1rem"><app-editors-panel kind="post" [itemId]="id()!" /></div> }`,
  styles: `
    fieldset.plain { border: 0; margin: 0; padding: 0; min-width: 0; }
    fieldset.plain:disabled input, fieldset.plain:disabled select { opacity: .75; cursor: not-allowed; }
    .edit-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(230px, 1fr)); gap: .4rem 1.4rem; align-items: start; }
    .edit-grid section { display: flex; flex-direction: column; gap: .2rem; min-width: 0; }
    .edit-grid h3 { margin: 0 0 .3rem; font-size: 1rem; }
    .edit-grid label { margin: 0 0 .3rem; }
  `,
})
export class PostEditPage {
  hasFlag = hasFlag; flip = flip;
  private api = inject(Api);
  private router = inject(Router);
  private auth = inject(Auth);
  /** Content Writers publish, delete and choose editors; a post's editors change its content only. */
  manage = () => this.auth.has(this.auth.roles.ContentWriter);
  /** Youth editors see who, when and where but can't change them (the server keeps them too). */
  youth = () => !this.manage() && (this.auth.me()?.actualUserType ?? this.auth.me()?.userType) === UserType.Scout;
  id = input<string>();
  /** ?page=1: a new page (from the Pages tab). */
  page = input<string>();
  /** The post's current attachments, so the picker can name them. */
  known = signal<any[]>([]);
  err = signal('');
  types = userTypeOptions;
  /** New posts start as drafts. */
  m: any = { title: '', description: '', audience: 0, isPublic: false, readRsvpRequired: false, notify: false, documentIds: [], focusDocumentId: null,
    isPublished: false, questions: [], isPage: false, pageSlug: '', showOnLocal: '', hideAfterLocal: '' };
  /** False while an existing post loads (the question editor starts from its questions). */
  ready = signal(false);
  async ngOnInit() {
    if (this.id()) {
      const p = await this.api.get(`/api/posts/${this.id()}`);
      this.m = { ...p, pageSlug: p.pageSlug ?? '', showOnLocal: toLocal(p.showOn), hideAfterLocal: toLocal(p.hideAfter), notify: false, documentIds: p.documents.map((d: any) => d.id),
        questions: p.questions.map((q: any) => ({ ...q, options: q.options.map((o: any) => ({ ...o })) })) };
      this.known.set(p.documents);
    }
    else if (this.page()) this.m.isPage = true;
    this.ready.set(true);
  }
  private body() {
    const m = this.m;
    return { ...m, showOn: toIso(m.showOnLocal), hideAfter: toIso(m.hideAfterLocal), pageSlug: m.isPage ? (m.pageSlug ?? '').trim().toLowerCase() || null : null, questions: m.questions.map((q: any) => ({ id: q.id ?? null, text: q.text, type: q.type, isRequired: q.isRequired,
      choiceCount: +q.choiceCount || 0, listId: q.type !== 1 ? q.listId ?? null : null, forUserTypes: q.forUserTypes ?? 0,
      options: q.options.map((o: any) => ({ id: o.id ?? null, text: o.text })), listItems: listChoices(q, false) })) };
  }
  /** An image put in the text is attached too (so whoever sees the post can open it). */
  imageAdded(d: PickerDoc) {
    if (!this.m.documentIds.includes(d.id)) this.m.documentIds = [...this.m.documentIds, d.id];
    if (!this.known().some(k => k.id === d.id)) this.known.update(k => [...k, d]);
  }
  saveAs(published: boolean) { this.m.isPublished = published; this.save(); }
  async save() {
    try {
      if (this.id()) { await this.api.put(`/api/posts/${this.id()}`, this.body()); this.router.navigate(['/posts', this.id()]); }
      else { const r = await this.api.post('/api/posts', this.body()); this.router.navigate(['/posts', r.id]); }
    } catch (e) { this.err.set(errorText(e)); }
  }
  async remove() { if (confirm('Delete this post?')) { await this.api.delete(`/api/posts/${this.id()}`); this.router.navigateByUrl('/posts'); } }
}
