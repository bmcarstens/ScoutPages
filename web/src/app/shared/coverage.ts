import { Component, computed, input } from '@angular/core';

/** Leadership and driver coverage of an event's attendees, from the API (EventCoverage). */
export interface Coverage {
  ok: boolean;
  missingFemaleLeader: boolean; missingMaleLeader: boolean; notTwoDeep: boolean; notEnoughDrivers: boolean;
  attendees: number; leaders: number; femaleYouth: number; maleYouth: number; femaleLeaders: number; maleLeaders: number;
  driversNeeded: boolean; drivers: number; seats: number;
}

/** What's short, with its emoji, in badge order. */
export function coverageShortfalls(c: Coverage) {
  return [
    c.missingFemaleLeader && { emoji: '👧', text: 'missing female leader' },
    c.missingMaleLeader && { emoji: '👦', text: 'missing male leader' },
    c.notEnoughDrivers && { emoji: '🚙', text: 'not enough drivers' },
    c.notTwoDeep && { emoji: '👥', text: 'not two-deep leadership' },
  ].filter(Boolean) as { emoji: string; text: string }[];
}

/**
 * One badge: a green check when attendance meets the youth protection and driver rules, otherwise a red badge with
 * an emoji for each shortfall (hover for the words). Nothing when no one is attending yet.
 */
@Component({
  selector: 'app-coverage-badge',
  template: `
  @if (coverage(); as c) {
    @if (c.ok) { <span class="badge green" title="Leadership and drivers are covered">✔</span> }
    @else { <span class="badge red" [title]="title()" [attr.aria-label]="title()">@for (s of short(); track s.emoji) {<span>{{ s.emoji }}</span>}</span> }
  }`,
})
export class CoverageBadge {
  coverage = input<Coverage | null | undefined>(null);
  short = computed(() => this.coverage() ? coverageShortfalls(this.coverage()!) : []);
  title = computed(() => 'Short: ' + this.short().map(s => s.text).join(', '));
}

/** The checks one by one, with counts (the RSVPs & positions page). */
@Component({
  selector: 'app-coverage-panel',
  template: `
  @if (coverage(); as c) {
    <ul class="coverage">
      <li [class.bad]="c.notTwoDeep">{{ c.notTwoDeep ? '👥 ✖' : '✔' }} Two-deep leadership: {{ c.leaders }} registered {{ c.leaders === 1 ? 'leader' : 'leaders' }} attending (at least 2)</li>
      @if (c.femaleYouth) {
        <li [class.bad]="c.missingFemaleLeader">{{ c.missingFemaleLeader ? '👧 ✖' : '✔' }} Female youth attending: {{ c.femaleLeaders }} female registered {{ c.femaleLeaders === 1 ? 'leader' : 'leaders' }} (at least 1)</li>
      }
      @if (c.maleYouth) {
        <li [class.bad]="c.missingMaleLeader">{{ c.missingMaleLeader ? '👦 ✖' : '✔' }} Male youth attending: {{ c.maleLeaders }} male registered {{ c.maleLeaders === 1 ? 'leader' : 'leaders' }} (at least 1)</li>
      }
      @if (c.driversNeeded) {
        <li [class.bad]="c.notEnoughDrivers">{{ c.notEnoughDrivers ? '🚙 ✖' : '✔' }} Drivers: {{ c.drivers }} {{ c.drivers === 1 ? 'leader' : 'leaders' }} driving, {{ c.seats }} seats with drivers, for {{ c.attendees }} attending</li>
      } @else {
        <li class="muted">Drivers aren't needed for this event.</li>
      }
    </ul>
  } @else { <p class="muted small">No one is attending yet.</p> }`,
  styles: `
    .coverage { list-style: none; padding: 0; margin: .4rem 0 0; }
    .coverage li { padding: .2rem 0; color: var(--green); }
    .coverage li.bad { color: var(--red); font-weight: 600; }
    .coverage li.muted { color: inherit; }
  `,
})
export class CoveragePanel {
  coverage = input<Coverage | null | undefined>(null);
}
