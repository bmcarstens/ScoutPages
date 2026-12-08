import { Component, OnDestroy, effect, inject, input, signal, untracked } from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { Api, errorText } from '../core/api';
import { Auth } from '../core/auth';
import { ChatButton } from '../shared/chat-button';
import { MemberRecordData, MemberRecordView, YptStatus, hasMemberRecord } from '../shared/member-record';

/**
 * A member's profile card: name, photo, rank and positions, their Member Record from Scoutbook (once synced), and a button to chat with them (a youth member's guardians
 * are added to the chat). A youth member's age is shown, never their birthday or contact details. Any signed-in,
 * approved member can view it.
 */
@Component({
  imports: [RouterLink, DatePipe, ChatButton, MemberRecordView],
  template: `
  @if (err()) { <div class="error">{{ err() }}</div> }
  @if (p(); as p) {
    <!-- The ScoutPages profile, and beside it (below on narrow screens) the Member Record from Scoutbook. -->
    <div style="display:flex;flex-wrap:wrap;gap:1rem;justify-content:center;align-items:flex-start;margin:1rem auto;max-width:1080px">
    <div class="card" style="flex:1 1 340px;max-width:520px;margin:0;text-align:center">
      @if (photo()) { <img [src]="photo()" [alt]="p.displayName" class="avatar" style="width:140px;height:140px"> }
      @else if (p.positionIconUrl) { <img [src]="p.positionIconUrl" [alt]="p.displayName" class="avatar position-avatar" style="width:140px;height:140px"> }
      @else { <div class="avatar" style="width:140px;height:140px;margin:0 auto;display:flex;align-items:center;justify-content:center;font-size:3rem;color:var(--muted)">{{ initials(p.displayName) }}</div> }
      <h1 style="margin:.6rem 0 .2rem">{{ p.displayName }}</h1>
      @if (p.isYouth && p.age != null) { <div class="muted">Age {{ p.age }}</div> }
      <div style="margin:.5rem 0"><app-chat-button [userId]="p.id" [userType]="p.isYouth ? 1 : undefined" /></div>
      @if (p.rank) { <div class="muted">@if (p.rankIconUrl) { <img class="patch lg" [src]="p.rankIconUrl" alt=""> }{{ p.rank }}</div> }
      @if (p.unit) { <div class="muted">@if (p.unitIconUrl) { <img class="patch lg" [src]="p.unitIconUrl" alt=""> }{{ p.unit }}</div> }
      @if (p.positions.length) {
        <h3 class="group-heading" style="margin-top:1rem">Positions</h3>
        <div class="badges" style="justify-content:center">@for (pos of p.positions; track $index) {
          <span class="badge green">@if (pos.iconUrl) { <img class="patch lg" [src]="pos.iconUrl" alt=""> }{{ pos.title }}</span> }</div>
      }
      @if (p.awards?.length) {
        <h3 class="group-heading" style="margin-top:1rem">Awards</h3>
        <div class="badges" style="justify-content:center">@for (w of p.awards; track $index) {
          <span class="badge amber" [title]="w.dateEarned ? 'Earned ' + (w.dateEarned | date: 'mediumDate') : ''">@if (w.iconUrl) { <img class="patch lg" [src]="w.iconUrl" alt=""> } @else { 🏅 }{{ w.title }}</span> }</div>
      }
      @if (canSeeFull()) { <p style="margin-top:1rem"><a [routerLink]="['/members', p.id]">{{ isMyScout() ? 'Update their profile' : 'Full profile' }}</a></p> }
    </div>
    @if (hasRecord(p.memberRecord, p.ypt)) {
      <div class="card" style="flex:1 1 340px;max-width:520px;margin:0">
        <h2 style="margin-top:0">Member Record</h2>
        <app-member-record [record]="p.memberRecord" [ypt]="p.ypt" [bare]="true" />
      </div>
    }
    </div>
  }`,
})
export class PersonPage implements OnDestroy {
  private api = inject(Api);
  private auth = inject(Auth);
  id = input.required<string>();
  p = signal<{ id: number; displayName: string; photoDocumentId?: number; isYouth?: boolean; age?: number | null; positionIconUrl?: string | null; rank?: string; rankIconUrl?: string; unit?: string; unitIconUrl?: string;
    positions: { title: string; iconUrl?: string }[]; awards?: { title: string; dateEarned?: string; iconUrl?: string }[]; memberRecord?: MemberRecordData | null; ypt?: YptStatus | null } | null>(null);
  photo = signal<string | null>(null);
  err = signal('');
  hasRecord = hasMemberRecord;
  initials = (name: string) => name.split(/\s+/).filter(Boolean).slice(0, 2).map(w => w[0].toUpperCase()).join('');
  /** The full profile is for the member, their guardians, leaders and User Managers. */
  canSeeFull = () => +this.id() === this.auth.me()?.id || this.auth.isLeader() || this.auth.has(this.auth.roles.UserManager) || this.isMyScout();
  /** Guardians open (and update) their youth members' full profiles. */
  isMyScout = () => (this.auth.me()?.scouts ?? []).some(s => s.id === +this.id());

  constructor() {
    // Going from one person's page to another reuses this page: load whenever the address changes.
    effect(() => { const id = this.id(); untracked(() => this.load(id)); });
  }

  private async load(id: string) {
    this.err.set('');
    if (this.photo()) { URL.revokeObjectURL(this.photo()!); this.photo.set(null); }
    try {
      const p = await this.api.get(`/api/users/${id}/card`);
      this.p.set(p);
      if (p.photoDocumentId) this.api.imageUrl(p.photoDocumentId).then(u => this.photo.set(u)).catch(() => {});
    } catch (e) { this.err.set(errorText(e)); }
  }

  ngOnDestroy() { if (this.photo()) URL.revokeObjectURL(this.photo()!); }
}
