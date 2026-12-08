import { Component, inject, signal } from '@angular/core';
import { DatePipe, JsonPipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Api, errorText } from '../core/api';
import { AdminTabs } from '../shared/admin-tabs';
import { MemberRecordView } from '../shared/member-record';

interface Item { name: string; status?: string | null; date?: string | null; startDate?: string | null; endDate?: string | null; program?: string | null; imageUrl?: string | null }
interface Unit { guid: string; name?: string | null; positions?: string[] }
interface Sets { both: string[]; onlyScoutbook: string[]; onlyScoutPages: string[] }

/**
 * Admin > Scoutbook test (System Managers): an experiment in reading a member from Scoutbook by BSA member ID and
 * seeing how they'd line up with the ScoutPages member who has the same member ID. Read only on both sides.
 */
@Component({
  imports: [FormsModule, DatePipe, JsonPipe, RouterLink, AdminTabs, MemberRecordView],
  template: `
  <app-admin-tabs active="scoutbook" />
  <div class="card" style="border-color:var(--amber)">
    <h2 style="margin-top:0">Scoutbook connection test</h2>
    <p class="small">An experiment that only <strong>reads</strong> Scoutbook: it never changes anything there. Looking a member up changes nothing in
      ScoutPages either; <strong>Sync</strong> saves what was found as the ScoutPages member's <em>Member Record</em> (shown on their profile card,
      replacing any earlier one, and recorded in the audit log). Scouting America publishes no
      Scoutbook API, so this uses the unofficial one behind Scoutbook Plus. It can change or stop working at any time, and using it may not be
      allowed by Scouting America's terms. You sign in with your own Scoutbook account and see only what that account can see.</p>
    <p class="small muted">Your password goes to Scoutbook once to sign in and is never saved. The sign-in is kept in the server's memory for at most
      2 hours, for you only. Contact, family, health and birth details are removed from everything shown here.</p>
  </div>
  @if (err()) { <div class="error">{{ err() }}</div> }

  @if (!session()?.signedIn) {
    <div class="card">
      <h2 style="margin-top:0">Sign in to Scoutbook</h2>
      <form (ngSubmit)="signIn()">
        <div class="row">
          <label>Scoutbook username <input name="u" [(ngModel)]="username" autocomplete="off" required></label>
          <label>Password <input name="p" type="password" [(ngModel)]="password" autocomplete="off" required></label>
        </div>
        <button [disabled]="busy() || !username || !password">{{ busy() ? 'Signing in…' : 'Sign in to Scoutbook' }}</button>
      </form>
    </div>
  } @else {
    <div class="card">
      <div class="between">
        <span>Signed in to Scoutbook @if (session()?.expiresAt) { <span class="muted small">until {{ session()!.expiresAt | date: 'shortTime' }}</span> }</span>
        <button class="small secondary" (click)="signOut()">Sign out of Scoutbook</button>
      </div>
      <div class="row" style="margin-top:.6rem">
        <label>Unit
          @if (units().length) {
            <select name="org" [(ngModel)]="org">
              @for (u of units(); track u.guid) { <option [value]="u.guid">{{ u.name || u.guid }}{{ u.positions?.length ? ' (' + u.positions!.join(', ') + ')' : '' }}</option> }
              <option value="">Other (enter its GUID)</option>
            </select>
          }
          @if (!units().length || !isListed()) { <input name="guid" [(ngModel)]="org" placeholder="Scoutbook organization GUID" style="margin-top:.3rem"> }
        </label>
        <label>BSA member ID <input name="m" [(ngModel)]="memberId" (keyup.enter)="lookup()" placeholder="e.g. 131234567"></label>
      </div>
      @if (unitsError()) { <p class="small muted">{{ unitsError() }}</p> }
      <div class="actions">
        <button (click)="lookup()" [disabled]="busy() || !memberId.trim() || !org.trim()">{{ busy() ? 'Working…' : 'Look up' }}</button>
        <!-- Only once the member is found in Scoutbook and a ScoutPages member has the same member ID. -->
        @if (result()?.canSync && result()?.memberId === memberId.trim()) {
          <button class="secondary" (click)="sync()" [disabled]="busy()" [title]="'Save this as the Member Record of ' + result()!.local.displayName + ' in ScoutPages'">Sync to {{ result()!.local.displayName }}</button>
        }
      </div>
      @if (synced(); as sy) { <div class="ok small" style="margin-top:.4rem">Saved {{ sy.displayName }}'s Member Record. <a [routerLink]="['/people', sy.userId]">See their profile</a></div> }
      <div style="border-top:1px solid var(--line);margin-top:.8rem;padding-top:.6rem">
        <button class="secondary" (click)="syncAll()" [disabled]="busy() || !org.trim()">{{ syncingAll() ? 'Syncing everyone… (this can take a few minutes)' : 'Sync all members' }}</button>
        <span class="small muted"> Every ScoutPages member with a member ID who's on this unit's Scoutbook rosters gets their Member Record saved.</span>
      </div>
      @if (allResult(); as a) {
        <div style="margin-top:.6rem">
          <div [class.ok]="!a.stopped && !a.failed" [class.warn]="a.stopped || a.failed" class="small">
            Synced {{ a.synced }} · not in Scoutbook {{ a.notFound }} · failed {{ a.failed }}@if (a.stopped) { · {{ a.stopped }} }</div>
          @for (e of a.rosterErrors; track $index) { <div class="warn small">{{ e }}</div> }
          <details style="margin-top:.4rem"><summary class="small">Each member ({{ a.results.length }})</summary>
            <div class="table-wrap"><table>
              <tr><th>Member</th><th>Member ID</th><th>Result</th><th>Saved</th></tr>
              @for (x of a.results; track x.userId) {
                <tr><td><a [routerLink]="['/people', x.userId]">{{ x.displayName }}</a></td><td>{{ x.memberId }}</td>
                  <td>{{ x.status === 'synced' ? 'Synced' : x.status === 'notFound' ? 'Not on the Scoutbook rosters' : 'Failed' }}
                    @for (e of x.errors ?? []; track $index) { <div class="muted small">{{ e }}</div> }</td>
                  <td class="small">@if (x.counts) { {{ x.counts.ranks }} ranks · {{ x.counts.meritBadges }} badges · {{ x.counts.awards }} awards · {{ x.counts.positions }} positions }</td></tr>
              }
            </table></div>
          </details>
        </div>
      }
    </div>
  }

  @if (result(); as r) {
    @for (e of r.errors; track $index) { <div class="warn small">{{ e }}</div> }
    @if (!r.found) {
      <div class="card"><p>Nobody with member ID <strong>{{ r.memberId }}</strong> is on this unit's Scoutbook rosters (that your account can see).</p>
        @if (r.local) { <p class="small">In ScoutPages it's <a [routerLink]="['/members', r.local.id]">{{ r.local.displayName }}</a>.</p> }</div>
    } @else {
      <div class="grid">
        <div class="card">
          <h2 style="margin-top:0">In Scoutbook</h2>
          <div><strong>{{ r.scoutbook.name }}</strong> <span class="muted small">{{ r.scoutbook.isYouth ? 'Youth' : 'Adult' }}</span></div>
          <div class="small">Member ID {{ r.scoutbook.memberId }}@if (r.scoutbook.userId) { · Scoutbook user {{ r.scoutbook.userId }} }</div>
          @if (r.scoutbook.isYouth) { <div>Rank: {{ r.scoutbook.rank || '—' }}</div> }
          @else { <div>Youth Protection Training: {{ r.scoutbook.yptExpiresOn ? (r.scoutbook.yptStatus === 'expired' ? 'expired ' : 'expires ') + (r.scoutbook.yptExpiresOn | date: 'mediumDate') : 'not found in the roster' }}</div> }
          @for (s of sections; track s.key) {
            @if (s.key !== 'meritBadges' && s.key !== 'ranks' || r.scoutbook.isYouth) {
              <h3 class="group-heading" style="margin-top:.8rem">{{ s.label }} ({{ r.scoutbook[s.key].length }})</h3>
              @for (i of r.scoutbook[s.key]; track $index) {
                <div class="small title-row" [style.min-height]="i.imageUrl ? '44px' : null">
                  <!-- Pictures come straight from Scoutbook; no referrer is sent with them. -->
                  @if (i.imageUrl && !broken()[i.imageUrl]) {
                    <img [src]="i.imageUrl" alt="" referrerpolicy="no-referrer" loading="lazy" (error)="markBroken(i.imageUrl)"
                      [style.width.px]="s.key === 'meritBadges' ? 40 : 28" [style.height.px]="s.key === 'meritBadges' ? 40 : 28" style="object-fit:contain;flex:0 0 auto">
                  }
                  <span>{{ i.name }}<span class="muted">{{ i.program ? ' · ' + i.program : '' }}{{ i.status ? ' · ' + i.status : '' }}{{ when(i.date) ? ' · ' + when(i.date) : (i.date === 'true' ? ' · completed' : '') }}{{ when(i.startDate) ? ' · from ' + when(i.startDate) : '' }}{{ when(i.endDate) ? ' to ' + when(i.endDate) : '' }}</span></span></div>
              } @empty { <div class="small muted">None listed.</div> }
            }
          }
        </div>
        <div class="card">
          <h2 style="margin-top:0">In ScoutPages</h2>
          @if (r.local; as l) {
            <div><a [routerLink]="['/members', l.id]"><strong>{{ l.displayName }}</strong></a> <span class="muted small">{{ l.userType === 1 ? 'Youth' : 'Adult' }}{{ l.isActive ? '' : ' · inactive' }}</span></div>
            @if (l.userType === 1) { <div>Rank: {{ l.rank || '—' }}</div> }
            <h3 class="group-heading" style="margin-top:.8rem">Awards ({{ l.awards.length }})</h3>
            @for (a of l.awards; track $index) { <div class="small">{{ a }}</div> } @empty { <div class="small muted">None.</div> }
            <h3 class="group-heading" style="margin-top:.8rem">Positions ({{ l.positions.length }})</h3>
            @for (p of l.positions; track $index) { <div class="small">{{ p }}</div> } @empty { <div class="small muted">None.</div> }
          } @else {
            <p class="muted">No ScoutPages member has member ID {{ r.memberId }}. Matching works on the member ID field of a member's profile.</p>
          }
        </div>
      </div>

      @if (r.comparison; as c) {
        <div class="card">
          <h2 style="margin-top:0">How they'd relate</h2>
          <div class="table-wrap"><table>
            <tr><th></th><th>Scoutbook</th><th>ScoutPages</th><th></th></tr>
            <tr><td>Name</td><td>{{ c.name.scoutbook }}</td><td>{{ c.name.scoutPages }}</td><td>{{ c.name.matches ? '✓ same' : '≠ differs' }}</td></tr>
            <tr><td>Member type</td><td>{{ c.memberType.scoutbook }}</td><td>{{ c.memberType.scoutPages }}</td><td>{{ c.memberType.matches ? '✓ same' : '≠ differs' }}</td></tr>
            @if (r.scoutbook.isYouth) {
              <tr><td>Rank</td><td>{{ c.rank.scoutbook || '—' }}</td><td>{{ c.rank.scoutPages || '—' }}</td><td>{{ c.rank.matches ? '✓ same' : '≠ differs' }}</td></tr>
            }
          </table></div>
          @for (s of setRows; track s.key) {
            <h3 class="group-heading" style="margin-top:.8rem">{{ s.label }}</h3>
            @let set = c[s.key];
            <div class="small">In both: {{ set.both.join(', ') || 'none' }}</div>
            <div class="small">Only in Scoutbook (would be added): {{ set.onlyScoutbook.join(', ') || 'none' }}</div>
            <div class="small">Only in ScoutPages: {{ set.onlyScoutPages.join(', ') || 'none' }}</div>
          }
          @if (r.scoutbook.isYouth) { <p class="small muted">Merit badges: {{ c.meritBadges.scoutbook }} in Scoutbook. {{ c.meritBadges.note }}</p> }
          <p class="small muted">Names are compared loosely (case, punctuation, "Scout"). Nothing is copied: this only shows how the records would line up.</p>
        </div>
      }

      <div class="card">
        <h2 style="margin-top:0">What Sync would save</h2>
        <p class="small muted">The Member Record as it would appear on the member's profile card: only completed ranks, merit badges and awards,
          and named positions, and (adults) when Youth Protection Training expires, which Sync also saves as their YPT status. Nothing private is kept.</p>
        <app-member-record [record]="r.memberRecord" />
        @if (!r.memberRecord?.rank && !r.memberRecord?.ranks?.length && !r.memberRecord?.meritBadges?.length && !r.memberRecord?.awards?.length && !r.memberRecord?.positions?.length && !r.memberRecord?.yptExpiresOn) {
          <p class="muted small">Nothing complete to save.</p>
        }
      </div>

      <details class="card">
        <summary>Raw Scoutbook data (private fields removed)</summary>
        <p class="small muted">Scoutbook doesn't document its fields, so the lists above are read from them loosely. This is what came back.</p>
        @for (k of rawKeys; track k) {
          @if (r.scoutbook.raw[k]) { <h3 class="group-heading">{{ k }}</h3><pre style="max-height:300px;overflow:auto;font-size:.75rem">{{ r.scoutbook.raw[k] | json }}</pre> }
        }
      </details>
    }
  }`,
})
export class ScoutbookTestPage {
  private api = inject(Api);
  session = signal<{ signedIn: boolean; userId?: string; expiresAt?: string } | null>(null);
  units = signal<Unit[]>([]);
  unitsError = signal('');
  result = signal<any>(null);
  err = signal('');
  busy = signal(false);
  username = ''; password = ''; org = ''; memberId = '';
  sections: { key: 'ranks' | 'meritBadges' | 'awards' | 'positions'; label: string }[] = [
    { key: 'ranks', label: 'Ranks' }, { key: 'meritBadges', label: 'Merit badges' }, { key: 'awards', label: 'Awards' }, { key: 'positions', label: 'Positions' },
  ];
  setRows: { key: 'awards' | 'positions'; label: string }[] = [{ key: 'awards', label: 'Awards' }, { key: 'positions', label: 'Current positions' }];
  rawKeys = ['roster', 'ranks', 'meritBadges', 'awards', 'leadership'];
  isListed = () => this.units().some(u => u.guid === this.org);
  /** Pictures that didn't load (left out rather than shown broken). */
  broken = signal<Record<string, boolean>>({});
  markBroken(url: string) { this.broken.update(b => ({ ...b, [url]: true })); }
  /** A Scoutbook date as text; '' for anything that isn't a date (Scoutbook's fields are loose). */
  when(v?: string | null) {
    const d = v ? new Date(v) : null;
    return d && !isNaN(d.getTime()) ? d.toLocaleDateString(undefined, { year: 'numeric', month: 'short', day: 'numeric' }) : '';
  }
  synced = signal<{ userId: number; displayName: string } | null>(null);
  syncingAll = signal(false);
  allResult = signal<any>(null);

  async syncAll() {
    if (!this.org.trim()) return;
    if (!confirm('Sync every ScoutPages member with a member ID from Scoutbook? Each one found gets their Member Record replaced. Nothing changes in Scoutbook.')) return;
    this.busy.set(true); this.syncingAll.set(true); this.err.set(''); this.allResult.set(null);
    try { this.allResult.set(await this.api.post('/api/scoutbook-test/sync-all', { organizationGuid: this.org })); }
    catch (e) {
      this.err.set(errorText(e));
      if (/expired/i.test(errorText(e))) this.session.set({ signedIn: false });
    }
    finally { this.busy.set(false); this.syncingAll.set(false); }
  }

  async sync() {
    const r = this.result();
    if (!r?.canSync) return;
    if (!confirm(`Save this Scoutbook record as ${r.local.displayName}'s Member Record in ScoutPages? It replaces any earlier one and shows on their profile card.`)) return;
    this.busy.set(true); this.err.set('');
    try { this.synced.set(await this.api.post('/api/scoutbook-test/sync', { memberId: r.memberId, organizationGuid: this.org })); }
    catch (e) {
      this.err.set(errorText(e));
      if (/expired/i.test(errorText(e))) this.session.set({ signedIn: false });
    }
    finally { this.busy.set(false); }
  }

  async ngOnInit() {
    try {
      this.session.set(await this.api.get('/api/scoutbook-test/session'));
      if (this.session()?.signedIn) this.showUnits(await this.api.get('/api/scoutbook-test/units'));
    } catch (e) { this.err.set(errorText(e)); }
  }

  private showUnits(r: { units: Unit[]; error?: string | null }) {
    this.units.set(r.units ?? []); this.unitsError.set(r.error ?? '');
    if (!this.org && r.units?.length) this.org = r.units[0].guid;
  }

  async signIn() {
    this.busy.set(true); this.err.set('');
    try {
      const r = await this.api.post<any>('/api/scoutbook-test/sign-in', { username: this.username, password: this.password });
      this.session.set(r); this.showUnits(r.units);
    } catch (e) { this.err.set(errorText(e)); }
    finally { this.password = ''; this.busy.set(false); }
  }

  async signOut() {
    try { await this.api.post('/api/scoutbook-test/sign-out'); } catch {}
    this.session.set({ signedIn: false }); this.units.set([]); this.result.set(null);
  }

  async lookup() {
    if (!this.memberId.trim() || !this.org.trim()) return;
    this.busy.set(true); this.err.set(''); this.result.set(null); this.synced.set(null);
    try { this.result.set(await this.api.post('/api/scoutbook-test/lookup', { memberId: this.memberId, organizationGuid: this.org })); }
    catch (e) {
      this.err.set(errorText(e));
      if (/expired/i.test(errorText(e))) this.session.set({ signedIn: false });
    }
    finally { this.busy.set(false); }
  }
}
