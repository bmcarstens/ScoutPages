import { Injectable, inject, signal, computed } from '@angular/core';
import { Api } from './api';
import { groupWord } from './enums';
import { UnitTypeInfo } from './unit-types';

export interface Lookups {
  /** The unit's type (1 troop, 2 pack, 4 custom, 5 district, or a site's own). Ranks, units and positions are already limited to it. */
  unitType: number;
  /** The unit's type: its words and the official sets it has (see core/unit-types). */
  unitTypeInfo?: UnitTypeInfo;
  ranks: { id: number; title: string; orgType: number; ordinal: number; iconUrl?: string | null }[];
  swimClassifications: { id: number; title: string; ordinal: number }[];
  units: { id: number; name: string; orgType: number; iconUrl?: string | null }[];
  /** In order, highest first (the unit's order on the Admin page). */
  positions: { id: number; title: string; orgType: number; userType: number; ordinal?: number; iconUrl?: string | null }[];
  /**
   * Positions held at events. fixed: Event Master and Health Officer (named by the unit type, always there); access: it
   * lets the person see the event's equipment and roster. Every other position can be renamed or removed.
   */
  eventPositions: { id: number; title: string; builtin: number | null; fixed: boolean; canRemove: boolean; access: boolean }[];
  roles: { id: number; title: string; userTypes: number }[];
  awards: { id: number; title: string; description?: string; iconUrl?: string | null }[];
  /** The health forms the unit collects (for its type), in order, with an optional link to the blank form. */
  healthFormTypes: HealthFormType[];
}

export interface HealthFormType { id: number; title: string; shortTitle?: string | null; url?: string | null; ordinal: number }

type PositionItem = Lookups['positions'][number];

/** Positions grouped by the member type they're for; empty groups left out. */
export function groupPositions(positions: PositionItem[], firstType?: number) {
  const order = [1, 4, 8, 2, 16];
  if (firstType && order.includes(firstType)) order.sort((a, b) => (b === firstType ? 1 : 0) - (a === firstType ? 1 : 0));
  const label: Record<number, string> = { 1: 'Youth positions', 2: 'Unit Adult positions', 4: 'Unit Registered Leader positions',
    8: 'External Registered Leader positions', 16: 'External Adult positions' };
  return order.map(t => ({ userType: t, label: label[t], items: positions.filter(p => p.userType === t) })).filter(g => g.items.length);
}

@Injectable({ providedIn: 'root' })
export class LookupService {
  private api = inject(Api);
  readonly data = signal<Lookups>({ unitType: 1, ranks: [], swimClassifications: [], units: [], positions: [], eventPositions: [], roles: [], awards: [], healthFormTypes: [] });
  /** Den, Patrol or Group (by the unit's type). */
  readonly groupWord = computed(() => groupWord(this.data().unitType));
  readonly directory = signal<{ id: number; displayName: string; userType: number; unit?: string }[]>([]);
  async load() { this.data.set(await this.api.get<Lookups>('/api/lookups')); return this.data(); }
  async loadDirectory() { this.directory.set(await this.api.get('/api/users/directory')); return this.directory(); }
}
