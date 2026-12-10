import { Component, computed, inject, input, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { LookupService } from '../core/lookups';

export interface MemberRecordEntry { name: string; date?: string | null; program?: string | null; imageUrl?: string | null }
export interface MemberRecordPosition { name: string; start?: string | null; end?: string | null; current: boolean; imageUrl?: string | null }
/** "Life Scout" ~ "life", "Den Chief" ~ "den chief": names compared loosely, to match the unit's own icons. */
const norm = (s: string) => s.toLowerCase().replace(/\b(scout|rank)\b/g, '').replace(/[^a-z0-9]+/g, ' ').trim();

/** Youth Protection Training status (from the member's profile). */
export interface YptStatus { expiresOn: string | null; status: 'current' | 'expiring' | 'expired' | 'unknown'; lapsed?: boolean }

/** Status of a training expiration date (valid through that day; "expiring" within 60 days). */
export function yptStatusOf(expiresOn?: string | null): YptStatus['status'] {
  if (!expiresOn) return 'unknown';
  const today = new Date().toISOString().slice(0, 10);
  if (expiresOn < today) return 'expired';
  const soon = new Date(Date.now() + 60 * 86400000).toISOString().slice(0, 10);
  return expiresOn <= soon ? 'expiring' : 'current';
}

/** Whether a record has anything to show beyond where it came from. */
export function hasMemberRecord(r?: MemberRecordData | null, ypt?: YptStatus | null): boolean {
  return (!!ypt && ypt.status !== 'unknown')
    || (!!r && !!(r.rank || r.ranks?.length || r.meritBadges?.length || r.awards?.length || r.positions?.length || r.yptExpiresOn));
}

export interface MemberRecordData {
  source: string; syncedAt: string; rank?: string | null; yptExpiresOn?: string | null;
  ranks?: MemberRecordEntry[]; meritBadges?: MemberRecordEntry[]; awards?: MemberRecordEntry[]; positions?: MemberRecordPosition[];
}

/**
 * "Member Record": what a remote system (Scoutbook) has for a member, saved by a User or System Manager's Scoutbook sync. Only what's
 * there is shown: an empty list or a missing value leaves its line out, and a record with nothing in it shows nothing.
 */
@Component({
  selector: 'app-member-record',
  imports: [DatePipe],
  template: `
  @if (hasAny()) {
    @let r = record();
    <section class="member-record" style="text-align:left" [style.margin-top]="bare() ? '0' : '1rem'">
      @if (!bare()) { <h3 class="group-heading">Member Record</h3> }
      @if (r) { <div class="muted small">From {{ r.source }}, {{ r.syncedAt | date: 'mediumDate' }}</div> }
      @if (yptShown(); as y) {
        <div style="margin-top:.4rem"><strong>Youth Protection Training:</strong>
          <span class="badge" [class.green]="y.status === 'current'" [class.amber]="y.status === 'expiring'" [class.red]="y.status === 'expired'">{{ yptLabels[y.status] }}</span>
          @if (y.expiresOn) { <span class="small muted"> {{ y.status === 'expired' ? 'expired' : 'expires' }} {{ y.expiresOn | date: 'mediumDate' }}</span> }
          @if (y.lapsed) { <div class="small muted">Lapsed: a Unit Adult's access only until it's renewed.</div> }
        </div>
      }
      @if (r?.rank) { <div style="margin-top:.4rem"><strong>Rank:</strong> {{ r!.rank }}</div> }
      @if (r?.ranks?.length) {
        <div style="margin-top:.6rem"><strong>Ranks earned</strong></div>
        @for (x of r!.ranks; track $index) {
          <div class="small title-row" style="margin:.15rem 0">
            @if (pic(x.imageUrl, 'rank', x.name); as src) { <img [src]="src" alt="" referrerpolicy="no-referrer" loading="lazy" (error)="markBroken(src)" style="width:32px;height:32px;object-fit:contain;flex:0 0 auto"> }
            <span>{{ x.name }}<span class="muted">{{ x.program ? ' · ' + x.program : '' }}{{ x.date ? ' · ' + (x.date | date: 'mediumDate') : '' }}</span></span></div>
        }
      }
      @if (r?.meritBadges?.length) {
        <div style="margin-top:.6rem"><strong>Merit badges ({{ r!.meritBadges!.length }})</strong></div>
        <div style="display:flex;flex-wrap:wrap;gap:.5rem;margin-top:.3rem">
          @for (b of r!.meritBadges; track $index) {
            <span class="small" style="display:inline-flex;flex-direction:column;align-items:center;width:84px;text-align:center"
              [title]="b.date ? 'Earned ' + (b.date | date: 'mediumDate') : b.name">
              <!-- Badge pictures come straight from Scoutbook; no referrer is sent with them. -->
              @if (b.imageUrl && !broken()[b.imageUrl]) { <img [src]="b.imageUrl" alt="" referrerpolicy="no-referrer" loading="lazy" (error)="markBroken(b.imageUrl)" style="width:48px;height:48px;object-fit:contain"> }
              <span>{{ b.name }}</span>
            </span>
          }
        </div>
      }
      @if (r?.awards?.length) {
        <div style="margin-top:.6rem"><strong>Awards</strong></div>
        @for (x of r!.awards; track $index) {
          <div class="small title-row" style="margin:.15rem 0">@if (pic(x.imageUrl, 'award', x.name); as src) { <img [src]="src" alt="" referrerpolicy="no-referrer" loading="lazy" (error)="markBroken(src)" style="width:28px;height:28px;object-fit:contain;flex:0 0 auto"> }
            <span>{{ x.name }}<span class="muted">{{ x.date ? ' · ' + (x.date | date: 'mediumDate') : '' }}</span></span></div>
        }
      }
      @if (r?.positions?.length) {
        <div style="margin-top:.6rem"><strong>Positions</strong></div>
        @for (p of r!.positions; track $index) {
          <div class="small title-row" style="margin:.15rem 0">
            @if (pic(p.imageUrl, 'position', p.name); as src) { <img [src]="src" alt="" referrerpolicy="no-referrer" loading="lazy" (error)="markBroken(src)" style="width:28px;height:28px;object-fit:contain;flex:0 0 auto"> }
            <span>{{ p.name }}<span class="muted">{{ p.current ? ' · current' : '' }}{{ p.start ? ' · from ' + (p.start | date: 'mediumDate') : '' }}{{ p.end ? ' to ' + (p.end | date: 'mediumDate') : '' }}</span></span></div>
        }
      }
    </section>
  }`,
})
export class MemberRecordView {
  private lookups = inject(LookupService);
  record = input<MemberRecordData | null | undefined>(null);
  /** The member's Youth Protection Training (from their profile, for those who may see it); else the record's own date. */
  ypt = input<YptStatus | null | undefined>(null);
  yptShown = computed<YptStatus | null>(() => {
    const y = this.ypt();
    if (y && y.status !== 'unknown') return y;
    const d = this.record()?.yptExpiresOn;
    return d ? { expiresOn: d, status: yptStatusOf(d) } : null;
  });
  yptLabels: Record<string, string> = { current: 'Current', expiring: 'Expiring soon', expired: 'Expired', unknown: 'Not recorded' };
  /** Hide the "Member Record" heading (when the page around it already says so). */
  bare = input(false);
  /** Shown only when there's something in it beyond where it came from. */
  hasAny = computed(() => hasMemberRecord(this.record(), this.ypt()));
  broken = signal<Record<string, boolean>>({});
  markBroken(url: string) { this.broken.update(b => ({ ...b, [url]: true })); }

  /** The unit's own rank, award and position icons by name, for things Scoutbook sent no picture for. */
  private icons = computed(() => {
    const d = this.lookups.data(), m = { rank: new Map<string, string>(), award: new Map<string, string>(), position: new Map<string, string>() };
    for (const r of d.ranks) if (r.iconUrl) m.rank.set(norm(r.title), r.iconUrl);
    for (const a of d.awards) if (a.iconUrl) m.award.set(norm(a.title), a.iconUrl);
    for (const p of d.positions) if (p.iconUrl) m.position.set(norm(p.title), p.iconUrl);
    return m;
  });

  /** Scoutbook's picture, else the unit's icon with the same name; null when there's none (or it didn't load). */
  pic(url: string | null | undefined, kind: 'rank' | 'award' | 'position', name: string): string | null {
    const candidates = [url, this.icons()[kind].get(norm(name))];
    return candidates.find(c => !!c && !this.broken()[c]) ?? null;
  }

  ngOnInit() { if (!this.lookups.data().ranks.length) this.lookups.load().catch(() => {}); }
}
