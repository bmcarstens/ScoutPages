import { Component, inject, signal } from '@angular/core';
import { Api, errorText } from '../core/api';
import { Auth } from '../core/auth';
import { UnitService } from '../core/unit';
import { orgTypeLabels } from '../core/enums';
import { SystemTabs } from '../shared/system-tabs';

/**
 * System Admin unit (multi-unit deployments): every other unit with its System Managers. Emulating one opens their
 * unit as them for up to 60 minutes; it's recorded in both units' audit logs and they're emailed.
 */
@Component({
  imports: [SystemTabs],
  template: `
  <h1>Units</h1>
  <app-system-tabs active="units" />
  @if (err()) { <div class="error">{{ err() }}</div> }
  <p class="muted small">Every unit on the site and its System Managers. To help a unit, sign in as one of its System Managers: it lasts up to
    60 minutes, is recorded in both units' audit logs, and they get an email saying who and when.</p>
  @for (u of list(); track u.id) {
    <div class="card">
      <div class="title-row"><strong>{{ u.name }}</strong>
        <span class="badges"><span class="badge">{{ types[u.unitType] }}</span><span class="badge">{{ u.members }} member{{ u.members === 1 ? '' : 's' }}</span>@if (u.unlisted) { <span class="badge" title="Not on the All units page">Unlisted</span> }</span></div>
      <div class="small muted"><a [href]="units.unitUrl(u.slug)" target="_blank" rel="noopener">/{{ u.slug }}</a>
        @if (u.customDomain) { · <a [href]="units.homeUrl(u)" target="_blank" rel="noopener">{{ u.customDomain }}</a> }</div>
      @for (m of u.systemManagers; track m.id) {
        <div class="between admin-row">
          <span>{{ m.displayName }} <span class="muted small">{{ m.email }}</span> @if (!m.isActive) { <span class="badge red">Inactive</span> }</span>
          <button class="small secondary" [disabled]="!m.isActive || busy()" (click)="emulate(u, m)">Sign in as {{ m.displayName }}</button>
        </div>
      } @empty { <p class="small muted">No System Manager yet (nobody has created the unit's first account).</p> }
    </div>
  } @empty { @if (loaded()) { <p class="muted">No other units yet.</p> } }`,
})
export class SystemUnitsPage {
  private api = inject(Api);
  private auth = inject(Auth);
  units = inject(UnitService);
  types = orgTypeLabels;
  list = signal<any[]>([]);
  loaded = signal(false);
  err = signal(''); busy = signal(false);

  async ngOnInit() {
    try { this.list.set(await this.api.get('/api/units/admin')); } catch (e) { this.err.set(errorText(e)); }
    this.loaded.set(true);
  }

  async emulate(u: any, m: any) {
    if (!confirm(`Sign in to ${u.name} as ${m.displayName}? It's recorded in both units' audit logs and ${m.displayName} is emailed.`)) return;
    this.busy.set(true); this.err.set('');
    try { await this.auth.emulateAcrossUnits(m.id); }
    catch (e) { this.err.set(errorText(e)); this.busy.set(false); }
  }
}
