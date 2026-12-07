import { Component, DestroyRef, inject, signal } from '@angular/core';
import { NavigationEnd, Router } from '@angular/router';
import { filter } from 'rxjs';
import { Api } from '../core/api';
import { orgTypeLabels } from '../core/enums';

interface Setting { label: string; value: string }
interface SetupInfo {
  mode: 'single' | 'multi'; publicUrl: string; apiUrl: string; database: string;
  signIn: Setting[]; email: Setting[]; storage: Setting[];
  unit: { slug: string; name: string; unitType: number } | null;
}

const databaseNames: Record<string, string> = { sqlite: 'SQLite', sqlserver: 'SQL Server', mysql: 'MySQL', postgres: 'PostgreSQL' };

/**
 * Until the site has its first member account: how the server is deployed (mode, addresses, database, sign-in methods,
 * email relay, storage and its encryption), so whoever is setting it up can check it first. The server only answers
 * while nobody has an account, so this hides itself after.
 */
@Component({
  selector: 'app-deployment-info',
  template: `
  @if (info(); as i) {
    <details class="card setup" open>
      <summary><strong>This site isn't set up yet</strong> <span class="muted small">· deployment details (shown until the first account is created)</span></summary>
      @if (originMismatch(i)) {
        <div class="warn">You're on <strong>{{ origin }}</strong> but PUBLIC_URL is <strong>{{ i.publicUrl }}</strong>. Links in emails, calendar
          feeds and social sign-in use PUBLIC_URL, so set it to the address members use.</div>
      }
      <div class="setup-grid">
        <section>
          <h3>Deployment</h3>
          <div><strong>Mode:</strong> {{ i.mode === 'multi' ? 'Multi-unit (many units, with a System Admin unit)' : 'Single unit' }}</div>
          @if (i.unit) { <div><strong>Unit:</strong> {{ i.unit.name }} ({{ unitType(i.unit.unitType) }})</div> }
          <div><strong>Site address:</strong> <span class="wrap">{{ i.publicUrl }}</span></div>
          <div><strong>API address:</strong> <span class="wrap">{{ i.apiUrl }}</span></div>
          <div><strong>Database:</strong> {{ dbName(i.database) }}</div>
        </section>
        <section>
          <h3>Sign-in</h3>
          @for (s of i.signIn; track s.label) { <div><strong>{{ s.label }}:</strong> {{ s.value }}</div> }
        </section>
        <section>
          <h3>Email</h3>
          @for (s of i.email; track s.label) { <div><strong>{{ s.label }}:</strong> <span class="wrap">{{ s.value }}</span></div> }
        </section>
        <section>
          <h3>Document storage</h3>
          @for (s of i.storage; track s.label) { <div><strong>{{ s.label }}:</strong> <span class="wrap">{{ s.value }}</span></div> }
        </section>
      </div>
      <p class="small muted">These come from the server's environment variables (see .env.example) and take effect after a restart. Once the first account
        exists, System Managers{{ i.mode === 'multi' ? ' of the System Admin unit' : '' }} see them under Admin › Environment.</p>
    </details>
  }`,
  styles: [`
    .setup summary { cursor: pointer; }
    .setup-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(260px, 1fr)); gap: .4rem 1.5rem; margin-top: .6rem; }
    .setup h3 { margin: .4rem 0 .3rem; font-size: 1rem; }
    .wrap { overflow-wrap: anywhere; }
  `],
})
export class DeploymentInfo {
  private api = inject(Api);
  origin = location.origin;
  info = signal<SetupInfo | null>(null);

  constructor() {
    this.load();
    // Shown until the first account is made: check again as pages change, so it goes away once it is.
    const sub = inject(Router).events.pipe(filter(e => e instanceof NavigationEnd)).subscribe(() => { if (this.info()) this.load(); });
    inject(DestroyRef).onDestroy(() => sub.unsubscribe());
  }

  private load() { this.api.get<SetupInfo>('/api/units/setup').then(i => this.info.set(i), () => this.info.set(null)); }

  dbName = (d: string) => databaseNames[d] ?? d;
  unitType = (t: number) => orgTypeLabels[t] ?? 'Unit';
  originMismatch = (i: SetupInfo) => !!i.publicUrl && i.publicUrl.replace(/\/+$/, '').toLowerCase() !== this.origin.toLowerCase();
}
