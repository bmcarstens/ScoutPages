import { Component, computed, input, model } from '@angular/core';
import { FormsModule } from '@angular/forms';

/** The US zones members are most likely to want, listed first. */
const COMMON = ['America/New_York', 'America/Chicago', 'America/Denver', 'America/Phoenix', 'America/Los_Angeles', 'America/Anchorage',
  'Pacific/Honolulu', 'America/Puerto_Rico', 'Pacific/Guam'];

const NAMES: Record<string, string> = {
  'America/New_York': 'Eastern', 'America/Chicago': 'Central', 'America/Denver': 'Mountain', 'America/Phoenix': 'Mountain (Arizona, no DST)',
  'America/Los_Angeles': 'Pacific', 'America/Anchorage': 'Alaska', 'Pacific/Honolulu': 'Hawaii', 'America/Puerto_Rico': 'Atlantic (Puerto Rico)',
  'Pacific/Guam': 'Chamorro (Guam)',
};

/** Every zone the browser knows (IANA names), or just the browser's own if it can't list them. */
export const allTimeZones: string[] = (Intl as any).supportedValuesOf?.('timeZone') ?? [Intl.DateTimeFormat().resolvedOptions().timeZone];

/** "UTC−06:00" for a zone right now. */
function offset(zone: string) {
  try {
    const part = new Intl.DateTimeFormat('en-US', { timeZone: zone, timeZoneName: 'longOffset' }).formatToParts(new Date())
      .find(p => p.type === 'timeZoneName')?.value ?? '';
    return part === 'GMT' ? 'UTC' : part.replace('GMT', 'UTC').replace('-', '−');
  } catch { return ''; }
}

const label = (zone: string) => {
  const name = NAMES[zone] ? `${NAMES[zone]} · ` : '';
  return `${name}${zone.replace(/_/g, ' ')} (${offset(zone)})`;
};

/**
 * A time zone dropdown (IANA names, with their UTC offset now): common US zones first, then every zone. The value is the
 * zone name, or null for "not set". A saved value the browser doesn't list stays selectable.
 */
@Component({
  selector: 'app-time-zone-select',
  imports: [FormsModule],
  template: `
  <select [ngModel]="value()" (ngModelChange)="value.set($event)" [attr.aria-label]="ariaLabel() || null" [name]="name()">
    <option [ngValue]="null">{{ blankLabel() }}</option>
    @if (unlisted(); as z) { <option [ngValue]="z">{{ z }}</option> }
    <optgroup label="United States">
      @for (z of common; track z.zone) { <option [ngValue]="z.zone">{{ z.label }}</option> }
    </optgroup>
    <optgroup label="All time zones">
      @for (z of others; track z.zone) { <option [ngValue]="z.zone">{{ z.label }}</option> }
    </optgroup>
  </select>`,
  styles: [`:host { display: block; } select { width: 100%; }`],
})
export class TimeZoneSelect {
  value = model<string | null | undefined>(null);
  blankLabel = input('Not set');
  ariaLabel = input('');
  name = input('timeZone');
  readonly common = COMMON.filter(z => allTimeZones.includes(z)).map(zone => ({ zone, label: label(zone) }));
  readonly others = allTimeZones.filter(z => !COMMON.includes(z)).map(zone => ({ zone, label: label(zone) }));
  /** A saved zone that isn't in the list (typed in before this was a dropdown, or unknown to this browser). */
  unlisted = computed(() => { const v = this.value(); return v && !allTimeZones.includes(v) ? v : null; });
}
