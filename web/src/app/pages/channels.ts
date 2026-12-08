import { Component, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { Api, errorText } from '../core/api';
import { Auth } from '../core/auth';
import { LookupService } from '../core/lookups';
import { Messaging } from '../core/messaging';
import { isRegisteredLeader, userTypeLabels, userTypeOptions } from '../core/enums';

@Component({
  imports: [RouterLink, FormsModule, DatePipe],
  template: `
  <div class="between"><h1>Messages</h1>
    <div class="actions">
      @if (isYpo()) { <label class="check" style="flex:0 0 auto"><input type="checkbox" [(ngModel)]="all" (change)="load()">All channels (Youth Protection)</label> }
      <button (click)="creating.set(!creating())" style="flex:0 0 auto">+ New channel</button>
    </div>
  </div>
  @if (creating()) {
    <div class="card">
      <p class="small muted">Youth protection: a channel with youth members must include two Unit Registered Leaders (or a Unit Registered Leader and an
        External Registered Leader), or each youth member's guardian. To chat with one member, use Chat on their profile: their guardians are added for you.</p>
      @if (err()) { <div class="error">{{ err() }}</div> }
      <label>Channel name <input [(ngModel)]="name"></label>
      <input placeholder="Filter members" [(ngModel)]="filter">
      <div style="max-height:260px;overflow:auto;margin:.5rem 0">
        @for (u of people(); track u.id) {
          <label class="check"><input type="checkbox" [checked]="picked.includes(u.id)" (change)="toggle(u.id)">{{ u.displayName }} <span class="muted small" style="margin-left:.4rem">{{ types[u.userType] }}</span></label>
        }
      </div>
      @if (isYpo()) {
        <div class="small muted" style="margin-top:.4rem">Youth Protection Officers can also put whole groups in the channel (members who join them later join it too):</div>
        <div>
          @for (o of typeOptions; track o.value) { <label class="check" style="display:inline-flex;margin-right:1rem"><input type="checkbox" [checked]="pickedTypes.includes(o.value)" (change)="toggleType(o.value)">{{ o.label }} (all)</label> }
          @for (u of lookups.data().units; track u.id) { <label class="check" style="display:inline-flex;margin-right:1rem"><input type="checkbox" [checked]="pickedUnits.includes(u.id)" (change)="toggleUnitGroup(u.id)">{{ u.name }}</label> }
        </div>
      }
      <div class="small">Adult leaders selected (including you): {{ leaderCount() }}</div>
      <button (click)="create()" [disabled]="!name">Create channel</button>
    </div>
  }
  @for (g of groups(); track g.title) {
    @if (g.items.length) {
      <h2>{{ g.title }} <span class="muted small">({{ g.items.length }})</span></h2>
      @for (c of g.items; track c.id) {
        <a class="card" [routerLink]="['/channels', c.id]" style="display:block;text-decoration:none;color:inherit">
          <div class="between">
            <span>
              @if (c.isMember) {
                <button class="small secondary" style="padding:0 .35rem;margin-right:.3rem" [attr.aria-label]="c.isFavorite ? 'Remove from favorites' : 'Add to favorites'"
                  [title]="c.isFavorite ? 'Remove from favorites' : 'Add to favorites'" (click)="$event.preventDefault(); $event.stopPropagation(); favorite(c)">{{ c.isFavorite ? '★' : '☆' }}</button>
              }
              <strong [style.font-weight]="c.unreadCount || c.mentioned ? 800 : 600">{{ c.name }}</strong>
              <span class="muted small">· {{ c.memberCount }} members</span>
            </span>
            <span class="badges">@if (c.mentioned) { <span class="badge mention" title="Someone @mentioned you here">&#64; Mentioned you</span> }
              @if (c.groups) { <span class="badge" title="Whole dens/patrols or member types are in this channel">Groups</span> }
              @if (c.unreadCount) { <span class="badge red">{{ c.unreadCount }} new</span> }
              @if (c.isDisabled) { <span class="badge red">Disabled: needs 2 adult leaders or a guardian</span> } @if (!c.isMember) { <span class="badge">Oversight</span> }</span></div>
          @if (c.lastMessage) { <div class="small muted">{{ c.lastMessage }} · {{ c.lastMessageAt | date: 'short' }}</div> }
        </a>
      }
    }
  }
  @if (!channels().length) { <p class="muted">No channels yet.</p> }`,
})
export class ChannelsPage {
  private api = inject(Api);
  private auth = inject(Auth);
  private router = inject(Router);
  private messaging = inject(Messaging);
  lookups = inject(LookupService);
  channels = signal<any[]>([]);
  creating = signal(false);
  err = signal('');
  name = ''; filter = ''; picked: number[] = []; all = false; pickedTypes: number[] = []; pickedUnits: number[] = [];
  typeOptions = userTypeOptions;
  types = userTypeLabels;
  private sub?: Subscription;
  isYpo = () => this.auth.has(this.auth.roles.YouthProtectionOfficer);
  people = () => this.lookups.directory().filter(u => u.id !== this.auth.me()?.id && (!this.filter || u.displayName.toLowerCase().includes(this.filter.toLowerCase())));
  leaderCount = () => {
    const me = this.auth.me();
    const ids = new Set(this.picked);
    return this.lookups.directory().filter(u => ids.has(u.id) && isRegisteredLeader(u.userType)).length + (me && isRegisteredLeader(me.userType) ? 1 : 0);
  };
  ngOnInit() {
    this.load(); this.lookups.loadDirectory(); this.lookups.load();
    this.sub = this.messaging.events$.subscribe(() => this.load());
  }
  ngOnDestroy() { this.sub?.unsubscribe(); }
  async load() { this.channels.set(await this.api.get('/api/channels', { all: this.all })); }
  /** Channels where you were @mentioned first, then favorites (read or not), then other channels with unread messages, then the rest. */
  groups = () => {
    const all = this.channels();
    return [
      { title: 'Important: you were mentioned', items: all.filter(c => c.mentioned) },
      { title: 'Favorites', items: all.filter(c => !c.mentioned && c.isFavorite) },
      { title: 'Unread', items: all.filter(c => !c.mentioned && !c.isFavorite && c.unreadCount > 0) },
      { title: all.some(c => c.mentioned || c.isFavorite || c.unreadCount) ? 'Other channels' : 'Channels', items: all.filter(c => !c.mentioned && !c.isFavorite && !c.unreadCount) },
    ];
  };
  async favorite(c: any) {
    this.err.set('');
    try { await this.api.put(`/api/channels/${c.id}/favorite`, { favorite: !c.isFavorite }); await this.load(); }
    catch (e) { this.err.set(errorText(e)); }
  }
  toggleType(t: number) { this.pickedTypes = this.pickedTypes.includes(t) ? this.pickedTypes.filter(x => x !== t) : [...this.pickedTypes, t]; }
  toggleUnitGroup(id: number) { this.pickedUnits = this.pickedUnits.includes(id) ? this.pickedUnits.filter(x => x !== id) : [...this.pickedUnits, id]; }
  toggle(id: number) { this.picked = this.picked.includes(id) ? this.picked.filter(x => x !== id) : [...this.picked, id]; }
  async create() {
    this.err.set('');
    try { const r = await this.api.post('/api/channels', { name: this.name, memberIds: this.picked,
      groups: [...this.pickedTypes.map(t => ({ unitId: null, userType: t })), ...this.pickedUnits.map(u => ({ unitId: u, userType: 0 }))] }); this.router.navigate(['/channels', r.id]); }
    catch (e) { this.err.set(errorText(e)); }
  }
}
