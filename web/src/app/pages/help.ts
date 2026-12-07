import { Component, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { marked } from 'marked';
import { Auth } from '../core/auth';
import { BrandingService } from '../core/branding';
import { UnitService } from '../core/unit';
import { HelpArticle, HelpReader, helpArticles, helpFor, helpTopics, helpWords } from '../help/articles';

/**
 * Help pages (Help under your name): short articles on common tasks, showing only those for the reader's member type,
 * roles, family and the unit's features, worded for the unit's type. /help lists them; /help/:slug shows one.
 */
@Component({
  imports: [FormsModule, RouterLink],
  template: `
  @if (article(); as a) {
    <p class="small"><a routerLink="/help">← All help</a></p>
    <article class="card help-article">
      <div class="small muted">{{ a.topic }}</div>
      <h1 style="margin-top:.2rem">{{ a.title }}</h1>
      <div class="md" [innerHTML]="html(a)" (click)="follow($event)"></div>
    </article>
    @if (related().length) {
      <h2>More about {{ a.topic.toLowerCase() }}</h2>
      <div class="help-grid">
        @for (x of related(); track x.slug) {
          <a class="card help-card" [routerLink]="['/help', x.slug]"><strong>{{ x.title }}</strong><span class="small muted">{{ x.summary }}</span></a>
        }
      </div>
    }
  } @else {
    <h1>Help</h1>
    @if (slug()) { <div class="error">That help page doesn't exist or isn't for your account. Here's everything that is.</div> }
    @if (!auth.approved()) {
      <div class="card small">Your account is waiting for a leader's approval. Until then you can update your profile; the rest of these
        guides apply once you're approved.</div>
    }
    <input type="search" placeholder="Search help…" [(ngModel)]="q" (ngModelChange)="query.set($event)" aria-label="Search help" style="max-width:420px">
    @for (g of groups(); track g.topic) {
      <h2>{{ g.topic }}</h2>
      <div class="help-grid">
        @for (x of g.articles; track x.slug) {
          <a class="card help-card" [routerLink]="['/help', x.slug]"><strong>{{ x.title }}</strong><span class="small muted">{{ x.summary }}</span></a>
        }
      </div>
    } @empty { <p class="muted">No help pages match “{{ query() }}”.</p> }
    <p class="small muted" style="margin-top:1.5rem">Can't find what you need? Ask your {{ reader().words.topLeader }} or any leader.</p>
  }`,
  styles: `
    .help-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(240px, 1fr)); gap: .75rem; }
    .help-card { display: flex; flex-direction: column; gap: .3rem; text-decoration: none; color: inherit; margin: 0; }
    .help-card:hover { border-color: var(--link); }
    .help-article { max-width: 760px; }
  `,
})
export class HelpPage {
  auth = inject(Auth);
  private branding = inject(BrandingService);
  private units = inject(UnitService);
  private router = inject(Router);
  /** From the route (/help/:slug). */
  slug = input<string>();
  q = '';
  query = signal('');

  reader = computed<HelpReader>(() => {
    const me = this.auth.me();
    const unitType = this.units.unit()?.unitType;
    return {
      userType: me?.userType ?? 0, roles: me?.roles ?? [], guardian: (me?.scouts.length ?? 0) > 0,
      messaging: this.branding.messagingFor(me?.userType), equipment: this.branding.equipmentEnabled(), healthUploads: this.branding.healthUploadsEnabled(),
      otherUnits: this.auth.otherUnits().length > 0, unitType, words: helpWords(unitType),
    };
  });

  /** The articles for this reader. */
  mine = computed(() => helpArticles.filter(a => helpFor(a, this.reader())));

  groups = computed(() => {
    const words = this.query().trim().toLowerCase().split(/\s+/).filter(Boolean);
    const r = this.reader();
    const hits = words.length
      ? this.mine().filter(a => { const text = `${a.title} ${a.summary} ${a.topic} ${a.body(r)}`.toLowerCase(); return words.every(w => text.includes(w)); })
      : this.mine();
    return helpTopics.map(topic => ({ topic, articles: hits.filter(a => a.topic === topic) })).filter(g => g.articles.length);
  });

  article = computed(() => this.mine().find(a => a.slug === this.slug()));
  related = computed(() => { const a = this.article(); return a ? this.mine().filter(x => x.topic === a.topic && x !== a) : []; });

  /** Links to the site's own pages stay in the app (under the unit's address); others open in a new tab. */
  private renderer = (() => {
    const r = new marked.Renderer();
    r.html = ({ text }) => text.replace(/&/g, '&amp;').replace(/</g, '&lt;');
    r.link = ({ href, tokens }) => {
      const label = marked.Parser.parseInline(tokens);
      return href.startsWith('/')
        ? `<a href="${this.units.pathSlug ? '/' + this.units.pathSlug : ''}${href}">${label}</a>`
        : `<a href="${href.replace(/"/g, '%22')}" target="_blank" rel="noopener noreferrer">${label}</a>`;
    };
    return r;
  })();

  html(a: HelpArticle) { return marked.parse(a.body(this.reader()).trim(), { async: false, gfm: true, renderer: this.renderer }) as string; }

  follow(e: MouseEvent) {
    const link = (e.target as HTMLElement).closest('a');
    const path = link?.getAttribute('href');
    if (!link || !path || link.target || e.ctrlKey || e.metaKey || e.shiftKey || e.button !== 0) return;
    const prefix = this.units.pathSlug ? '/' + this.units.pathSlug : '';
    if (!path.startsWith('/')) return;
    e.preventDefault();
    this.router.navigateByUrl(prefix && path.startsWith(prefix + '/') ? path.slice(prefix.length) : path);
  }
}
