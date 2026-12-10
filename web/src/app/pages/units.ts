import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Api, errorText } from '../core/api';
import { UnitInfo, UnitService } from '../core/unit';
import { offeredUnitTypes, unitTypeInfo, unitTypeName } from '../core/unit-types';

const typeName = unitTypeName;

/** A unit on the units page: its site title, logo and header colors, so its card looks like its site. */
interface UnitCard extends UnitInfo { title: string; logoUrl: string | null; headerBackground: string | null; headerText: string | null }

/**
 * Multi-unit deployments: every unit on the site (searchable by name and location), each in its own colors and
 * linking to its own pages, and a link to create one.
 */
@Component({
  imports: [RouterLink, FormsModule],
  template: `
  <div class="between"><h1>Units</h1><a class="btn" routerLink="/units/new">Create a unit</a></div>
  <p class="muted">Choose your pack or troop to sign in or see its public events and news.</p>
  @if (err()) { <div class="error">{{ err() }}</div> }
  @if (units().length > 0) {
    <input class="unit-search" type="search" [ngModel]="q()" (ngModelChange)="q.set($event)" placeholder="Search by unit name, city or state" aria-label="Search units">
  }
  <div class="unit-list">
    @for (u of shown(); track u.id) {
      <a class="unit-card" [href]="units_.homeUrl(u, '/?from=units')" [style.background]="u.headerBackground || null" [style.color]="u.headerText || null">
        @if (u.logoUrl) { <img class="unit-logo" [src]="u.logoUrl" alt=""> }
        @else { <span class="unit-logo unit-initial" aria-hidden="true">{{ initial(u) }}</span> }
        <span class="unit-text">
          <span class="unit-name">{{ u.title || u.name }} <span class="unit-type">{{ type(u.unitType) }}</span></span>
          @if (place(u)) { <span class="unit-place">{{ place(u) }}</span> }
          <span class="unit-address">{{ address(u) }}</span>
        </span>
      </a>
    } @empty {
      @if (loaded()) { <p class="muted">{{ units().length ? 'No units match "' + q() + '".' : 'No units yet. Create the first one.' }}</p> }
    }
  </div>
`,
  styles: [`
    .unit-search { width: 100%; max-width: 480px; margin: 0 0 1rem; }
    .unit-list { display: grid; grid-template-columns: repeat(auto-fill, minmax(300px, 1fr)); gap: .8rem; }
    .unit-card { display: flex; align-items: center; gap: .9rem; padding: .9rem 1rem; border-radius: var(--radius); text-decoration: none;
      background: #2f5d3a; color: #fff; box-shadow: 0 1px 3px rgba(0,0,0,.15); transition: transform .1s, box-shadow .1s; min-height: 84px; }
    .unit-card:hover, .unit-card:focus-visible { transform: translateY(-1px); box-shadow: 0 4px 12px rgba(0,0,0,.2); }
    .unit-logo { flex: 0 0 56px; width: 56px; height: 56px; object-fit: contain; border-radius: 8px; }
    .unit-initial { display: grid; place-items: center; font-size: 1.6rem; font-weight: 700; background: rgba(255,255,255,.15); }
    .unit-text { display: flex; flex-direction: column; gap: .15rem; min-width: 0; }
    .unit-name { font-weight: 700; font-size: 1.05rem; }
    .unit-type { font-weight: 400; font-size: .75rem; padding: .05rem .4rem; border-radius: 999px; border: 1px solid currentColor; opacity: .85; margin-left: .3rem; vertical-align: middle; }
    .unit-place { font-size: .9rem; opacity: .9; }
    .unit-address { font-size: .8rem; opacity: .75; overflow-wrap: anywhere; }
  `],
})
export class UnitsPage {
  private api = inject(Api);
  private router = inject(Router);
  units_ = inject(UnitService);
  all = signal<UnitCard[]>([]);
  loaded = signal(false);
  err = signal('');
  q = signal('');
  type = typeName;
  units = computed(() => this.all().filter(u => !u.isSystemAdmin));
  /** Units whose name, site title, city or state contain every word searched for. */
  shown = computed(() => {
    const words = this.q().toLowerCase().split(/[\s,]+/).filter(Boolean);
    return this.units().filter(u => {
      const text = [u.name, u.title, u.city, u.state, u.slug, u.customDomain].filter(Boolean).join(' ').toLowerCase();
      return words.every(w => text.includes(w));
    });
  });

  place = (u: UnitCard) => [u.city, u.state].filter(Boolean).join(', ');
  initial = (u: UnitCard) => (u.title || u.name).replace(/^(troop|pack)\s+/i, '').charAt(0).toUpperCase();
  /** Its own domain, else this site's address with its slug. */
  address = (u: UnitCard) => u.customDomain || `${location.host}/${u.slug}`;

  async ngOnInit() {
    if (!this.units_.multi) { this.router.navigateByUrl('/'); return; }
    try { this.all.set(await this.api.get('/api/units')); } catch (e) { this.err.set(errorText(e)); }
    this.loaded.set(true);
  }
}

/**
 * Multi-unit deployments: creates a unit (name, address, troop or pack) with the official ranks, positions and awards
 * for its type, then opens its sign-up page for the first account, which gets every role.
 */
@Component({
  imports: [FormsModule, RouterLink],
  template: `
  <a routerLink="/units">← All units</a>
  <h1>Create a unit</h1>
  @if (!units_.hasSystemAdmin) {
    <div class="warn">This is the first unit on the site, so it becomes the <strong>System Admin</strong> unit: its System Managers look
      after every other unit (and can sign in as their System Managers to help). Create your own pack or troop after it.</div>
  }
  @if (err()) { <div class="error">{{ err() }}</div> }
  <form class="card" style="max-width:560px" (ngSubmit)="create()">
    <label>Name * <input name="name" [(ngModel)]="name" (ngModelChange)="nameChanged()" maxlength="200" placeholder="Troop 12 Springfield" required></label>
    @if (!firstAdmin) {
      <div class="row">
        <label>City <input name="city" [(ngModel)]="city" maxlength="100" placeholder="Springfield"></label>
        <label>State <input name="state" [(ngModel)]="state" maxlength="50" placeholder="IL"></label>
      </div>
    }
    <label>Address *
      <div class="row" style="align-items:center;gap:.3rem"><span class="muted" style="flex:0 0 auto">{{ origin }}/</span>
        <input name="slug" [(ngModel)]="slug" (ngModelChange)="slugEdited = true" maxlength="40" pattern="[a-z0-9-]+" required></div></label>
    <p class="small muted" style="margin-top:-.4rem">Lowercase letters, digits and hyphens. Members use this address (or {{ slug || 'slug' }}.{{ host }}
      if the site is set up for subdomains). It can be changed later on the unit's Admin page (Unit tab).</p>
    @if (firstAdmin) {
      <div><span class="muted small">Type:</span> <strong>Custom</strong> <span class="small muted">(site administration: no official ranks, positions or awards)</span></div>
      <p class="small muted">Next, you create the System Admin unit's first account, which gets every role.</p>
    } @else {
      <div><span class="muted small">Type *</span>
        @for (t of types; track t.id) {
          <label class="check" style="display:inline-flex;margin:0 1rem 0 0"><input type="radio" name="t" [value]="t.id" [(ngModel)]="unitType">{{ t.name }}@if (t.description) { <span class="muted small">&nbsp;({{ t.description }})</span> }</label>
        }
      </div>
      <p class="small muted">{{ startsWith() }} Next, you create the unit's first account, which gets every role.</p>
    }
    @if (social().length) {
      <p class="small muted">You can create that account with {{ socialList() }}, or with an email address and password.</p>
    }
    <button type="submit" [disabled]="busy() || !name.trim() || !slug.trim()">{{ busy() ? 'Creating…' : 'Create unit' }}</button>
  </form>`,
})
export class CreateUnitPage {
  private api = inject(Api);
  units_ = inject(UnitService);
  origin = location.origin;
  host = location.host;
  /** No System Admin unit yet: this one is it (type Custom, suggested name and address). */
  firstAdmin = !this.units_.hasSystemAdmin;
  name = this.firstAdmin ? 'System Admin' : ''; slug = this.firstAdmin ? 'system-admin' : '';
  /** The types a unit can be (from the server's config/unit-types). */
  types = offeredUnitTypes();
  unitType = this.firstAdmin ? 4 : (this.types[0]?.id ?? 1); slugEdited = false;
  city = ''; state = '';
  err = signal(''); busy = signal(false);
  /** Social sign-in providers set up on the server: the first account can use one. */
  social = signal<string[]>([]);
  socialList = () => { const s = this.social(); return s.length > 1 ? s.slice(0, -1).join(', ') + ' or ' + s[s.length - 1] : s[0]; };

  ngOnInit() { this.api.get<{ external: string[] }>('/api/auth/providers').then(p => this.social.set(p.external ?? []), () => {}); }

  /** What a unit of the chosen type starts with. */
  startsWith() {
    const t = unitTypeInfo(+this.unitType);
    const sets = [t.ranks?.name ? `${t.ranks.name} ranks` : '', t.positions?.name ? `${t.positions.name} positions` : '',
      t.awards?.name ? t.awards.name.toLowerCase() : ''].filter(x => x);
    if (!sets.length) return `A ${t.name.toLowerCase()} unit starts without official ranks, positions or awards: you add your own on its Admin page.`;
    const list = sets.length > 1 ? sets.slice(0, -1).join(', ') + ' and ' + sets[sets.length - 1] : sets[0];
    return `The unit starts with the official ${list}, with their emblems${!t.youthMessaging ? ', with Messaging off for youth members' : ''}.`;
  }

  nameChanged() {
    if (!this.slugEdited)
      this.slug = this.name.trim().toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '').slice(0, 40);
  }

  async create() {
    this.busy.set(true); this.err.set('');
    try {
      const r = await this.api.post<{ registerUrl: string }>('/api/units', { name: this.name.trim(), slug: this.slug.trim(), unitType: +this.unitType,
        city: this.city.trim() || null, state: this.state.trim() || null });
      location.assign(r.registerUrl);
    } catch (e) { this.err.set(errorText(e)); this.busy.set(false); }
  }
}
