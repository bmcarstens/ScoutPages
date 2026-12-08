import { Component, DestroyRef, ElementRef, Injector, afterNextRender, computed, effect, inject, input, model, output, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { marked } from 'marked';
import { htmlToMarkdown } from './paste-markdown';

/**
 * Markdown to HTML. Raw HTML in the text is escaped, and the [innerHTML] binding is sanitized by Angular
 * (scripts, event handlers and javascript: links are removed).
 */
const renderer = new marked.Renderer();
renderer.html = ({ text }) => text.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
renderer.link = ({ href, title, tokens }) => {
  const label = marked.Parser.parseInline(tokens);
  const t = title ? ` title="${title.replace(/"/g, '&quot;')}"` : '';
  return `<a href="${href.replace(/"/g, '%22')}"${t} target="_blank" rel="noopener noreferrer">${label}</a>`;
};
export const renderMarkdown = (text: string | null | undefined) =>
  marked.parse(text ?? '', { async: false, gfm: true, breaks: true, renderer }) as string;

/** Shows Markdown text (posts, event descriptions, messages). */
@Component({
  selector: 'app-markdown',
  template: `<div class="md" [innerHTML]="html()"></div>`,
})
export class MarkdownView {
  text = input<string | null | undefined>('');
  html = computed(() => renderMarkdown(this.text()));
}

/**
 * Markdown editor: a toolbar for common formatting, plus Write/Preview tabs. In compact mode (chat) there is no
 * preview tab and Enter sends (Shift+Enter for a new line).
 */
@Component({
  selector: 'app-markdown-editor',
  imports: [FormsModule, MarkdownView],
  template: `
  <div class="md-editor" [class.compact]="compact()">
    <div class="md-toolbar">
      <button type="button" title="Bold (Ctrl+B)" (click)="wrap('**', '**', 'bold')"><b>B</b></button>
      <button type="button" title="Italic (Ctrl+I)" (click)="wrap('*', '*', 'italic')"><i>I</i></button>
      <button type="button" title="Link" (click)="link()">🔗</button>
      @if (!compact()) { <button type="button" title="Heading" (click)="prefix('## ')">H</button> }
      <button type="button" title="Quote" (click)="prefix('> ')">❝</button>
      <button type="button" title="Bulleted list" (click)="prefix('- ')">•</button>
      <button type="button" title="Numbered list" (click)="prefix('1. ')">1.</button>
      @if (!compact()) {
        <span class="spacer"></span>
        <button type="button" class="tab" [class.active]="!previewing()" (click)="previewing.set(false)">Write</button>
        <button type="button" class="tab" [class.active]="previewing()" (click)="previewing.set(true)">Preview</button>
      }
    </div>
    @if (previewing()) {
      <div class="md-preview">@if (value()) { <app-markdown [text]="value()" /> } @else { <span class="muted small">Nothing to preview.</span> }</div>
    } @else {
      <textarea #area [name]="name()" [ngModel]="value()" (ngModelChange)="value.set($event)" [placeholder]="placeholder()" [rows]="rows()"
        (keydown)="keydown($event)" (paste)="paste($event)" (input)="fit()" [style.min-height]="compact() ? 'auto' : minHeight()"
        [style.max-height]="compact() ? '200px' : null"></textarea>
    }
    @if (!compact()) { <div class="small muted">Markdown supported: **bold**, *italic*, [link](https://…), lists, ## headings.</div> }
  </div>`,
  styles: `
    .md-toolbar { display: flex; gap: .2rem; flex-wrap: wrap; align-items: center; margin-bottom: .2rem; }
    .md-toolbar button { background: var(--card); color: var(--ink); border: 1px solid var(--line); padding: .1rem .5rem; font-size: .85rem; min-width: 2rem; justify-content: center; }
    .md-toolbar .spacer { flex: 1; }
    .md-toolbar .tab.active { background: var(--button-bg); color: var(--button-text); border-color: var(--button-bg); }
    .md-preview { border: 1px solid var(--line); border-radius: 6px; padding: .5rem .6rem; min-height: 90px; background: var(--card); }
    textarea { resize: vertical; overflow-y: hidden; }
    .compact textarea { overflow-y: auto; }
  `,
})
export class MarkdownEditor {
  value = model<string>('');
  name = input('md');
  placeholder = input('');
  rows = input(6);
  minHeight = input('140px');
  compact = input(false);
  /** Compact mode: Enter pressed without Shift. */
  send = output<void>();
  previewing = signal(false);
  area = viewChild<ElementRef<HTMLTextAreaElement>>('area');

  constructor() {
    // The box grows to fit everything in it (no inner scrollbar) as the text changes: typing, toolbar buttons, a
    // pasted or loaded value, coming back from Preview, or the box getting narrower.
    effect(() => { this.value(); this.area(); afterNextRender(() => this.fit(), { injector: this.injector }); });
    const resized = () => this.fit();
    addEventListener('resize', resized);
    inject(DestroyRef).onDestroy(() => removeEventListener('resize', resized));
  }
  private injector = inject(Injector);

  /** Sets the box's height to its content's (at least its minimum height; compact boxes stop at their maximum). */
  fit() {
    const el = this.area()?.nativeElement;
    if (!el || !el.isConnected) return;
    const scrollY = window.scrollY;
    el.style.height = 'auto';
    const border = el.offsetHeight - el.clientHeight;
    el.style.height = el.scrollHeight + border + 'px';
    // Shrinking to 'auto' for a moment can scroll the page up when the box is long; keep the reader's place.
    if (window.scrollY !== scrollY) window.scrollTo({ top: scrollY });
  }

  keydown(e: KeyboardEvent) {
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'b') { e.preventDefault(); this.wrap('**', '**', 'bold'); }
    else if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'i') { e.preventDefault(); this.wrap('*', '*', 'italic'); }
    else if (this.compact() && e.key === 'Enter' && !e.shiftKey && !e.isComposing) { e.preventDefault(); this.send.emit(); }
  }

  /**
   * Formatted text pasted from a web page, Word, Google Docs or an email comes in as Markdown: bold, italic, links,
   * headings, lists and quotes are kept; fonts, colors, images and layout are dropped. Plain text pastes as it is.
   */
  paste(e: ClipboardEvent) {
    const html = e.clipboardData?.getData('text/html');
    const el = this.area()?.nativeElement;
    if (!html || !el) return;
    const md = htmlToMarkdown(html);
    if (!md) return;
    e.preventDefault();
    const v = this.value() ?? '', s = el.selectionStart, end = el.selectionEnd;
    this.update(v.slice(0, s) + md + v.slice(end), s + md.length, s + md.length);
  }

  /** Wraps the selection (or a placeholder word) in before/after markers. */
  wrap(before: string, after: string, placeholder: string) {
    const el = this.area()?.nativeElement;
    if (!el) return;
    const v = this.value() ?? '', s = el.selectionStart, e = el.selectionEnd;
    const sel = v.slice(s, e) || placeholder;
    this.update(v.slice(0, s) + before + sel + after + v.slice(e), s + before.length, s + before.length + sel.length);
  }

  link() {
    const el = this.area()?.nativeElement;
    if (!el) return;
    const v = this.value() ?? '', s = el.selectionStart, e = el.selectionEnd;
    const label = v.slice(s, e) || 'link text';
    const text = `[${label}](https://)`;
    const urlStart = s + label.length + 3;
    this.update(v.slice(0, s) + text + v.slice(e), urlStart, urlStart + 8);
  }

  /** Adds a prefix to every selected line (lists, headings, quotes). */
  prefix(p: string) {
    const el = this.area()?.nativeElement;
    if (!el) return;
    const v = this.value() ?? '';
    const start = v.lastIndexOf('\n', el.selectionStart - 1) + 1;
    const end = el.selectionEnd;
    let n = 0;
    const lines = v.slice(start, end).split('\n').map(l => p === '1. ' ? `${++n}. ${l}` : p + l).join('\n');
    this.update(v.slice(0, start) + lines + v.slice(end), start + lines.length, start + lines.length);
  }

  /** Puts the cursor at the end of the text (after a reply's quote is filled in). */
  focusEnd() {
    setTimeout(() => {
      const el = this.area()?.nativeElement;
      if (!el) return;
      el.focus();
      el.setSelectionRange(el.value.length, el.value.length);
      this.fit();
    });
  }

  private update(text: string, selStart: number, selEnd: number) {
    this.value.set(text);
    const el = this.area()?.nativeElement;
    setTimeout(() => { if (el) { el.value = text; el.focus(); el.setSelectionRange(selStart, selEnd); } });
  }
}
