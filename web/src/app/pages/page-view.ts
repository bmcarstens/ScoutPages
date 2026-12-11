import { Component, effect, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api, errorText } from '../core/api';
import { Auth } from '../core/auth';
import { MarkdownView, inlineDocIds } from '../shared/markdown';
import { Attachments } from '../shared/attachments';
import { FocusImage } from '../shared/focus-image';
import { isScheduled, scheduleLabel } from '../core/schedule';

/**
 * A page's content (a post marked as a page): title, focus image, text and attachments. Used here and on the home page
 * (without the title).
 */
@Component({
  selector: 'app-page-content',
  imports: [RouterLink, MarkdownView, Attachments, FocusImage],
  template: `
  @let p = page();
  @if (showTitle()) {
    <div class="between"><h2 style="margin:0">{{ p.title }}</h2>
      @if (auth.has(auth.roles.ContentWriter)) { <a class="btn secondary small" [routerLink]="['/posts', p.id, 'edit']">Edit</a> }</div>
  } @else if (auth.has(auth.roles.ContentWriter)) {
    <a class="btn secondary small" style="float:right" [routerLink]="['/posts', p.id, 'edit']" [title]="'Edit ' + p.title">Edit</a>
  }
  @if (p.isPublished === false) { <div class="warn small">Draft: only Content Writers can see this page.</div> }
  @if (scheduled(p)) { <div class="warn small scheduled-note">Published, but not visible to members yet ({{ scheduleLabel(p) }}). Only Content Writers can see it now.</div> }
  <div class="focus-wrap" style="margin:.8rem 0">
    @if (p.focusDocumentId) { <app-focus-image [docId]="p.focusDocumentId" [alt]="p.title" /> }
    <app-markdown [text]="p.description" />
  </div>
  <app-attachments [docs]="withoutFocus(p)" />
  @if (p.hasQuestions && auth.loggedIn()) { <p><a [routerLink]="['/posts', p.id]">Answer the questions</a></p> }`,
})
export class PageContent {
  scheduled = isScheduled; scheduleLabel = scheduleLabel;
  auth = inject(Auth);
  page = input.required<any>();
  /** Off on the home page: its content blocks show just their text. */
  showTitle = input(true);
  withoutFocus = (p: any) => { const inline = inlineDocIds(p.description); return (p.documents ?? []).filter((d: any) => d.id !== p.focusDocumentId && !inline.has(d.id)); };
}

/** /pages/{slug}: a page a Content Writer published there. Public pages open without signing in. */
@Component({
  imports: [RouterLink, PageContent],
  template: `
  @if (err()) {
    <div class="error">{{ err() }}</div>
    @if (!auth.loggedIn()) { <p><a routerLink="/login">Sign in</a> if it's for members.</p> }
  }
  @if (page(); as p) { <div class="card"><app-page-content [page]="p" /></div> }`,
})
export class PageViewPage {
  private api = inject(Api);
  auth = inject(Auth);
  slug = input<string>();
  page = signal<any>(null);
  err = signal('');

  constructor() {
    // Following a link from one page to another reuses this component: load whenever the address changes.
    effect(() => { const s = this.slug(); if (s) this.load(s); });
  }

  private async load(slug: string) {
    this.err.set('');
    try { this.page.set(await this.api.get(`/api/pages/${encodeURIComponent(slug)}`)); }
    catch (e) { this.page.set(null); this.err.set(errorText(e)); }
  }
}
