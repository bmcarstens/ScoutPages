import { Component, inject, OnDestroy, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { Api, errorText } from '../core/api';
import { AdminTabs } from '../shared/admin-tabs';

/**
 * How the server is set up: the API, storage location and email relay, and the environment variables it reads (values
 * are never shown). Only for System Managers of the unit that runs the site: the System Admin unit (multi-unit
 * deployments) or the one unit.
 */
@Component({
  imports: [AdminTabs, DatePipe],
  template: `
  <app-admin-tabs active="environment" />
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
      @if (enc(); as e) {
        <div class="card">
          <h2 style="margin-top:0">Document encryption</h2>
          <div><strong>Encryption at rest:</strong> {{ e.encrypted ? 'AES-256-GCM' : 'Off' }}</div>
          <div><strong>Storage:</strong> {{ e.provider }} <span style="word-break:break-all">{{ e.location }}</span></div>
          <div><strong>Current key:</strong> {{ e.keySource === 'generated' ? 'made by this server (storage.key in the data protection key folder)' : 'STORAGE_ENCRYPTION_KEY' }}</div>
          @if (e.rotation.state === 'off') {
            <p class="muted small">{{ e.newKeySet ? 'STORAGE_ENCRYPTION_NEW_KEY is the same as the current key: nothing to change.' :
              'To change the key, set STORAGE_ENCRYPTION_NEW_KEY to a new key (openssl rand -base64 32) and restart. Documents are then re-encrypted in the background, with progress shown here.' }}</p>
          } @else {
            <h3>Key rotation: {{ stateText(e.rotation.state) }}</h3>
            <progress [value]="e.rotation.done + e.rotation.failed" [max]="e.rotation.total || 1" style="width:100%"></progress>
            <div>{{ e.rotation.done }} of {{ e.rotation.total }} file(s) on the new key ({{ e.rotation.percent }}%)@if (e.rotation.failed) {, <span style="color:var(--red)">{{ e.rotation.failed }} failed</span> }</div>
            @if (e.rotation.startedAt) { <div class="muted small">Started {{ e.rotation.startedAt | date:'medium' }}@if (e.rotation.finishedAt) {, finished {{ e.rotation.finishedAt | date:'medium' }} }</div> }
            @if (e.rotation.lastError) { <div class="muted small">Last failure: {{ e.rotation.lastError }} (details in the server log)</div> }
            @if (e.rotation.state === 'complete') {
              <p class="small">Every document is on the new key. Now move the new key into STORAGE_ENCRYPTION_KEY, clear STORAGE_ENCRYPTION_NEW_KEY and restart.</p>
            } @else if (e.rotation.state === 'failed') {
              <p class="small">Some documents couldn't be re-encrypted (see the server log). Keep both keys set; a restart tries them again.</p>
            } @else {
              <p class="muted small">Both keys open documents meanwhile. Keep both keys set until this is complete.</p>
            }
          }
        </div>
      }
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
export class EnvironmentPage implements OnDestroy {
  private api = inject(Api);
  err = signal('');
  server = signal<any>(null);
  /** Document encryption and the key rotation's progress (refreshed while it runs). */
  enc = signal<any>(null);
  private poll?: ReturnType<typeof setTimeout>;

  stateText(s: string) {
    return ({ waiting: 'starting', running: 'in progress', complete: 'complete', failed: 'finished with failures' } as Record<string, string>)[s] ?? s;
  }

  private async loadEncryption() {
    try {
      const e = await this.api.get('/api/system/encryption');
      this.enc.set(e);
      if (e.rotation.state === 'waiting' || e.rotation.state === 'running') this.poll = setTimeout(() => this.loadEncryption(), 3000);
    } catch { /* the rest of the page still shows */ }
  }

  ngOnDestroy() { clearTimeout(this.poll); }
  groups = signal<{ section: string; items: { name: string; description: string }[] }[]>([]);

  async ngOnInit() {
    try {
      this.server.set(await this.api.get('/api/system/server'));
      this.loadEncryption();
      const vars: { name: string; section: string; description: string }[] = await this.api.get('/api/system/environment');
      const sections = [...new Set(vars.map(v => v.section))];
      this.groups.set(sections.map(section => ({ section, items: vars.filter(v => v.section === section) })));
    } catch (e) { this.err.set(errorText(e)); }
  }
}
