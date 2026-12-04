import { Component, inject, signal } from '@angular/core';
import { Api, errorText } from '../core/api';
import { SystemTabs } from '../shared/system-tabs';

/**
 * How the server is set up: the API, storage location and email relay, and the environment variables it reads (values
 * are never shown). Only for System Managers of the unit that runs the site: the System Admin unit (multi-unit
 * deployments) or the one unit.
 */
@Component({
  imports: [SystemTabs],
  template: `
  <h1>System</h1>
  <app-system-tabs active="environment" />
  @if (err()) { <div class="error">{{ err() }}</div> }
  @if (server(); as i) {
    <div class="grid">
      <div class="card">
        <h2 style="margin-top:0">API</h2>
        <div><strong>API URL:</strong> {{ i.apiUrl }}</div>
        <div><strong>Public URL:</strong> {{ i.publicUrl }}</div>
        <div><strong>Deployment:</strong> {{ i.multiUnit ? 'Multi-unit' : 'Single unit' }} (DEPLOYMENT_MODE)</div>
        <div><strong>Database:</strong> {{ i.database }}</div>
        <div><strong>Email + password sign-in:</strong> {{ i.localLogin ? 'On' : 'Off' }}</div>
      </div>
      <div class="card">
        <h2 style="margin-top:0">Storage location</h2>
        @for (s of i.storage; track s.label) { <div><strong>{{ s.label }}:</strong> <span style="word-break:break-all">{{ s.value }}</span></div> }
      </div>
      <div class="card">
        <h2 style="margin-top:0">Email relay</h2>
        @for (s of i.email; track s.label) { <div><strong>{{ s.label }}:</strong> <span style="word-break:break-all">{{ s.value }}</span></div> }
      </div>
    </div>
  }
  <p class="muted small">The server is configured with these environment variables, set where it runs (the container, App Service settings or
    an .env file) and read when it starts. Values aren't shown here. A change takes effect after a restart. The full annotated list is in .env.example.</p>
  @for (g of groups(); track g.section) {
    <div class="card">
      <h2 style="margin-top:0">{{ g.section }}</h2>
      <dl class="env-list">
        @for (v of g.items; track v.name) {
          <dt><code>{{ v.name }}</code></dt>
          <dd>{{ v.description }}</dd>
        }
      </dl>
    </div>
  }`,
})
export class EnvironmentPage {
  private api = inject(Api);
  err = signal('');
  server = signal<any>(null);
  groups = signal<{ section: string; items: { name: string; description: string }[] }[]>([]);

  async ngOnInit() {
    try {
      this.server.set(await this.api.get('/api/system/server'));
      const vars: { name: string; section: string; description: string }[] = await this.api.get('/api/system/environment');
      const sections = [...new Set(vars.map(v => v.section))];
      this.groups.set(sections.map(section => ({ section, items: vars.filter(v => v.section === section) })));
    } catch (e) { this.err.set(errorText(e)); }
  }
}
