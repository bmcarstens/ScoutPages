import { Component, ElementRef, HostListener, afterNextRender, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { Api, errorText } from './core/api';
import { Auth, OtherUnit, UnitLook } from './core/auth';
import { Messaging } from './core/messaging';
import { BrandingService, defaultFavicon } from './core/branding';
import { UnitService } from './core/unit';
import { CONTACT_EMAIL, SUPPORT_URL } from './core/site-info';
import { HealthAccessDialog } from './shared/health-access';
import { DeploymentInfo } from './shared/deployment-info';
import { LICENSE_NAME } from './pages/license';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, HealthAccessDialog, DeploymentInfo],
  template: `
  <header class="topbar no-print">
    <!-- The unit's name goes home; its pages (posts published at /pages/...) drop down under it, when there are any:
         on hover, or with the ▾ button (phones). -->
    <div class="brand-menu" [class.open]="pagesOpen()" [class.closed]="brandMenuClosed()" (mouseleave)="brandMenuClosed.set(false)">
      <a class="brand" routerLink="/">
        @if (branding.shown().logoUrl; as logo) { <img [src]="logo" alt=""> } @else { ⚜ }
        {{ branding.shown().siteName }}
      </a>
      @if (pages().length) {
        <button type="button" class="brand-caret" (click)="$event.stopPropagation(); brandMenuClosed.set(false); pagesOpen.set(!pagesOpen())"
          aria-haspopup="true" [attr.aria-expanded]="pagesOpen()" aria-label="Pages">▾</button>
        <div class="nav-drop-menu brand-pages" (click)="closeBrandMenu()">
          <a routerLink="/" routerLinkActive="active" [routerLinkActiveOptions]="{ exact: true }">Home</a>
          @for (p of pages(); track p.id) {
            <a [routerLink]="['/pages', p.pageSlug]" routerLinkActive="active">{{ p.title }}</a>
          }
        </div>
      }
    </div>
    @if (auth.me(); as me) {
      <button class="menu-btn" (click)="menuOpen.set(!menuOpen())" [attr.aria-label]="menuOpen() ? 'Close menu' : 'Menu'"
        [attr.aria-expanded]="menuOpen()" aria-controls="main-menu">
        {{ menuOpen() ? '✕' : '☰' }}
        @if (!menuOpen() && (messaging.unread() || messaging.mentions())) { <span class="menu-dot" aria-hidden="true"></span> }
      </button>
      <nav id="main-menu" [class.open]="menuOpen()" (click)="menuOpen.set(false)">
        @if (auth.approved()) {
          <a routerLink="/events" routerLinkActive="active">Events</a>
          <a routerLink="/posts" routerLinkActive="active">Posts</a>
          @if (branding.messagingFor(auth.me()?.userType)) { <a routerLink="/channels" routerLinkActive="active">Messages @if (messaging.mentions()) { <span class="badge mention" [attr.aria-label]="messaging.mentions() + ' with a mention of you'" title="Someone @mentioned you">@{{ messaging.mentions() }}</span> }
            @if (messaging.unread()) { <span class="badge red" [attr.aria-label]="messaging.unread() + ' unread'">{{ messaging.unread() }}</span> }</a> }
          <a routerLink="/documents" routerLinkActive="active">Documents</a>
          @if (auth.has(auth.roles.EventManager)) { <a routerLink="/lists" routerLinkActive="active">Lists</a> }
          @if (branding.equipmentEnabled()) { <a routerLink="/equipment" routerLinkActive="active">Equipment</a> }
          @if (isSiteAdmin()) { <a routerLink="/manage-units" routerLinkActive="active">Units</a> }
        }
        <span class="spacer"></span>
        @if (units.noSlug) { <a [href]="units.allUnitsUrl()">All units</a> }
        <!-- The member: their name opens their public profile; hovering shows their menu (on phones, its items are listed). -->
        <div class="user-menu" [class.closed]="userMenuClosed()" (mouseleave)="userMenuClosed.set(false)">
          <a class="user-name" (focusin)="userMenuClosed.set(false)" [routerLink]="auth.approved() ? ['/people', me.id] : ['/profile']" [title]="'Your public profile'">
            @if (avatar()) { <img class="user-avatar" [src]="avatar()" alt=""> }
            @else if (me.positionIconUrl) { <img class="user-avatar position-avatar" [src]="me.positionIconUrl" alt=""> }
            @else { <span class="user-avatar user-initials" aria-hidden="true">{{ initials(me.displayName) }}</span> }
            <span>{{ me.displayName }}</span>
          </a>
          <!-- Choosing an item closes the menu (it would otherwise stay open while the pointer or focus is still on it). -->
          <div class="user-menu-items" (click)="closeUserMenu()">
            <a routerLink="/profile" routerLinkActive="active">Profile</a>
            @if (auth.approved()) {
              @if (auth.isLeader() || auth.has(auth.roles.UserManager) || auth.has(auth.roles.HealthOfficer) || auth.has(auth.roles.SystemManager)) {
                <a routerLink="/members" routerLinkActive="active">Members</a>
              }
              @if (auth.canEmail() || auth.isYpo()) { <a routerLink="/email" routerLinkActive="active">Email members</a> }
              @if (auth.has(auth.roles.UserManager) || auth.has(auth.roles.SystemManager)) {
                <a routerLink="/admin" routerLinkActive="active">Admin</a>
              }
              <a routerLink="/invite" routerLinkActive="active">Invite</a>
            }
            <a routerLink="/help" routerLinkActive="active">Help</a>
            @if (auth.approved() && branding.links().length) {
              <!-- Links: the unit's link to another site (Scoutbook for packs and troops) and its other links (set on Admin > Unit). -->
              <div class="user-menu-heading">Links</div>
              @for (x of branding.links(); track $index) {
                <a [href]="x.url" target="_blank" rel="noopener noreferrer" [title]="'Opens ' + x.url + ' in a new tab'">{{ x.label }} ↗</a>
              }
              @if (!auth.otherUnits().length) { <div class="user-menu-divider" role="separator"></div> }
            }
            @if (auth.otherUnits().length) {
              <!-- Your accounts in other units (same social sign-in): switch without signing in again. -->
              <div class="user-menu-heading">Switch unit</div>
              @if (auth.currentUnit(); as cu) {
                <span class="unit-switch current" title="The unit you're in"><img class="unit-icon" [src]="unitIcon(cu.look)" alt="">
                  <span>{{ cu.name }}</span><span class="unit-here" aria-label="(current)">✓</span></span>
              }
              @for (u of auth.otherUnits(); track u.id) {
                <a class="unit-switch" href="" (click)="$event.preventDefault(); switchUnit(u)" [title]="'Open ' + u.name + ' as ' + u.displayName">
                  <img class="unit-icon" [src]="unitIcon(u.look)" alt=""><span>{{ u.name }}</span></a>
              }
              <div class="user-menu-divider" role="separator"></div>
            }
            <a href="" (click)="$event.preventDefault(); logout()">Sign out</a>
          </div>
        </div>
      </nav>
    } @else {
      <nav class="open-static"><span class="spacer"></span>
        <!-- Only on the site's own address: a unit's page (slug, subdomain or custom domain) doesn't point elsewhere. -->
        @if (units.noSlug) { <a [href]="units.allUnitsUrl()">All units</a> }
        <!-- The front page is the System Admin unit's: its sign-in (/login) isn't advertised. -->
        @if (!units.needsUnit() && !units.isDefault && !units.noSlug) { <a routerLink="/login">Sign in</a> }</nav>
    }
  </header>
  @if (menuOpen()) { <div class="menu-backdrop no-print" (click)="menuOpen.set(false)"></div> }
  @if (auth.me()?.emulatedBy; as by) {
    <div class="warn no-print" style="margin:0;border-radius:0;display:flex;gap:1rem;align-items:center;flex-wrap:wrap">
      <span>Viewing as <strong>{{ auth.me()!.displayName }}</strong> (emulated by {{ by.displayName }}). Everything you do is recorded as this member.</span>
      <button class="small" (click)="auth.stopEmulating()">Stop emulating</button>
    </div>
  }
  @if (auth.me(); as me) {
    @if (me.email && !me.emailConfirmed && !me.emulatedBy) {
      <div class="warn no-print" style="margin:0;border-radius:0;display:flex;gap:1rem;align-items:center;flex-wrap:wrap">
        <span>Confirm your email address (<strong>{{ me.email }}</strong>): open the link we sent to it. Until then you won't get any email notifications.</span>
        <button class="small secondary" (click)="resendConfirmation()" [disabled]="confirmSent()">{{ confirmSent() ? 'Sent' : 'Send the link again' }}</button>
        <a routerLink="/profile" class="small">Wrong address? Change it</a>
        @if (confirmError()) { <span class="small">{{ confirmError() }}</span> }
      </div>
    }
    @if (me.ypt?.lapsed) {
      <div class="warn no-print" style="margin:0;border-radius:0">
        Your Youth Protection Training has lapsed, so you have a Unit Adult's access only until it's renewed. Renew it with Scouting America,
        then ask your Youth Protection Officer to update it (<a routerLink="/profile">your profile</a>).
      </div>
    }
  }
  <main><app-deployment-info /><router-outlet /></main>
  <app-health-access />
  <footer #footer class="site-footer no-print">
    <p><a routerLink="/terms">Terms of service</a> · <a routerLink="/privacy">Privacy policy</a>
      · <a routerLink="/license" rel="license" title="ScoutPages is free to use and modify, but not for commercial use">{{ licenseName }}</a>
      · <a [href]="'mailto:' + contactEmail">{{ contactEmail }}</a>
      @if (units.multi) { · <a [href]="units.allUnitsUrl()">All units</a> }
      @if (supportUrl) { · <a [href]="supportUrl" target="_blank" rel="noopener">☕ Support the mission: buy a coffee</a> }
      @if (version(); as v) { · <span class="version" [title]="'Built ' + v.builtAt + (v.commit ? ' from commit ' + v.commit : '')">v{{ v.version }}</span> }</p>
  </footer>
  <div class="toasts no-print" aria-live="polite">
    @for (t of messaging.toasts(); track t.id) {
      <div class="toast" (click)="messaging.open(t)">
        <button class="x" (click)="$event.stopPropagation(); messaging.dismiss(t.id)">×</button>
        <strong>{{ t.title }}</strong><div>{{ t.body }}</div>
      </div>
    }
  </div>`,
})
export class App {
  auth = inject(Auth);
  messaging = inject(Messaging);
  branding = inject(BrandingService);
  units = inject(UnitService);
  supportUrl = SUPPORT_URL;
  contactEmail = CONTACT_EMAIL;
  licenseName = LICENSE_NAME;
  /** System Managers of the System Admin unit (multi-unit deployments), not while emulating: the Units page. */
  isSiteAdmin = () => this.units.multi && !!this.units.unit()?.isSystemAdmin && this.auth.has(this.auth.roles.SystemManager) && !this.auth.me()?.emulatedBy;
  private router = inject(Router);
  private api = inject(Api);
  menuOpen = signal(false);
  /** Set after choosing an item in the user menu; cleared when the pointer leaves it or focus comes back to the name. */
  userMenuClosed = signal(false);
  /** Pages with an address the visitor can see (public ones when signed out). */
  pages = signal<{ id: number; title: string; pageSlug: string }[]>([]);
  pagesOpen = signal(false);
  /** Just chose a page: hide the menu even though the pointer is still over it. */
  brandMenuClosed = signal(false);
  /** The unconfirmed-email banner: a new link was sent, or why it wasn't. */
  confirmSent = signal(false);
  confirmError = signal('');
  async resendConfirmation() {
    this.confirmError.set('');
    try { await this.api.post('/api/auth/confirm-email/send'); this.confirmSent.set(true); }
    catch (e) { this.confirmError.set(errorText(e)); }
  }
  /** The signed-in member's photo for the header (an object URL), or null for their initials. */
  avatar = signal<string | null>(null);
  initials = (name: string) => name.split(/\s+/).filter(Boolean).slice(0, 2).map(w => w[0].toUpperCase()).join('');

  /**
   * The build's version, written by the Docker build to version.json: yy.m.d.HHmmss (UTC) and the commit, as
   * "26.12.8.203015_8fe0625". Not shown in development, where there's no such file.
   */
  version = signal<{ version: string; builtAt: string; commit?: string } | null>(null);
  private async loadVersion() {
    try {
      const r = await fetch('/version.json', { cache: 'no-store' });
      if (r.ok && r.headers.get('content-type')?.includes('json')) this.version.set(await r.json());
    } catch { /* development: no version file */ }
  }

  constructor() {
    this.loadVersion();
    this.branding.load();
    if (this.auth.token()) this.auth.load();
    // Connect to live messaging whenever someone is signed in; reconnect when the identity changes (emulation).
    const userId = computed(() => this.auth.approved() && this.branding.messagingFor(this.auth.me()?.userType) ? this.auth.me()?.id : undefined);
    effect(async () => {
      const id = userId();
      await this.messaging.stop();
      if (id) this.messaging.start();
    });
    // The header shows the member's photo; it's fetched with the sign-in (photos aren't public).
    effect(() => {
      const docId = this.auth.me()?.photoDocumentId;
      const old = untracked(this.avatar);
      if (old) { URL.revokeObjectURL(old); this.avatar.set(null); }
      if (docId) this.api.imageUrl(docId).then(u => this.avatar.set(u)).catch(() => {});
    });
    // The pages menu: loaded for whoever is signed in (or nobody), and again after a post or page is edited.
    effect(() => { this.auth.me()?.id; this.auth.approved(); this.loadPages(); });
    let editing = false;
    this.router.events.subscribe(e => {
      if (!(e instanceof NavigationEnd)) return;
      if (editing) this.loadPages();
      editing = /\/posts\/(new|\d+\/edit)/.test(e.urlAfterRedirects);
    });
  }

  private loadPages() {
    if (this.units.needsUnit()) return;
    this.api.get<any[]>('/api/pages').then(p => this.pages.set(p.filter(x => x.isPublished !== false && x.isVisible !== false))).catch(() => this.pages.set([]));
  }

  /** The pinned footer's height (it wraps on narrow screens), so the page can leave room for it. */
  private footer = viewChild<ElementRef<HTMLElement>>('footer');
  private footerSize = afterNextRender(() => {
    const el = this.footer()?.nativeElement;
    if (!el) return;
    const set = () => document.documentElement.style.setProperty('--footer-h', `${el.offsetHeight}px`);
    new ResizeObserver(set).observe(el);
    set();
  });

  /** A click anywhere else closes the pages drop-down. */
  @HostListener('document:click')
  closePages() { this.pagesOpen.set(false); }

  closeBrandMenu() {
    this.pagesOpen.set(false);
    this.brandMenuClosed.set(true);
    (document.activeElement as HTMLElement | null)?.blur();
  }

  logout() { this.auth.logout(); }
  /** A unit's icon in the Switch unit menu: its logo, else the default logo (⚜) in its header colors. */
  unitIcon(look?: UnitLook | null) {
    return look?.logoUrl || defaultFavicon(look?.headerBackground || '#2f5d3a', look?.headerText || '#ffffff');
  }

  async switchUnit(u: OtherUnit) {
    try { await this.auth.switchUnit(u); }
    catch { alert(`Couldn't open ${u.name}. Sign in there instead.`); }
  }

  /** Escape closes the phone menu. */
  @HostListener('document:keydown.escape')
  closeUserMenu() {
    this.userMenuClosed.set(true);
    (document.activeElement as HTMLElement | null)?.blur();
  }

  closeMenu() { this.menuOpen.set(false); this.pagesOpen.set(false); }
}
