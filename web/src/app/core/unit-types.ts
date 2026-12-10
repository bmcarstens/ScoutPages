/**
 * The unit types (troop, pack, district, custom, and any a site adds in config/unit-types on the server), read once
 * before the app starts (see main.ts), so names, words and colors are at hand without waiting.
 */
export interface UnitTypeWords {
  youth: string; youths: string; group: string; groups: string; program: string; topLeader: string; unit: string; groupExample?: string | null;
}

export interface UnitTypeInfo {
  id: number; key: string; name: string; plural: string; description?: string | null;
  /** Offered for a new unit (or a unit changing type). */
  offered: boolean;
  words: UnitTypeWords;
  /** A new unit's colors over the site defaults. */
  colors: Record<string, string>;
  /** False: youth members get no email themselves (their guardians do), as in a pack. */
  youthEmail: boolean;
  youthMessaging: boolean;
  features: { scoutbookSync: boolean };
  memberIdLabel?: string | null;
  /** The official sets the Admin page can add (null: the type has none). */
  ranks?: { key: string; name: string; count: number } | null;
  positions?: { key: string; name: string; count: number } | null;
  awards?: { name: string; count: number } | null;
  healthForms?: { name: string; count: number } | null;
}

const genericWords: UnitTypeWords = {
  youth: 'youth member', youths: 'youth members', group: 'group', groups: 'groups', program: 'the program', topLeader: 'unit leader', unit: 'unit',
};

let types: UnitTypeInfo[] = [];

/** Reads the unit types (before the app starts). A failure leaves generic names and words. */
export async function loadUnitTypes() {
  try {
    const r = await fetch('/api/units/types');
    if (r.ok) types = await r.json();
  } catch { /* generic names until the next load */ }
}

/** Every known type (offered or not), in order. */
export const allUnitTypes = () => types;
/** The types a unit can be made (or changed to). */
export const offeredUnitTypes = () => types.filter(t => t.offered);

/** A type by number; an unknown one gets generic words. */
export function unitTypeInfo(id: number | undefined | null): UnitTypeInfo {
  return types.find(t => t.id === id) ?? {
    id: id ?? 0, key: 'unit', name: id === 3 ? 'Admin' : 'Unit', plural: 'units', offered: false, words: genericWords, colors: {},
    youthEmail: true, youthMessaging: true, features: { scoutbookSync: false },
  };
}

export const unitTypeName = (id: number | undefined | null) => unitTypeInfo(id).name;

export const capitalize = (s: string) => (s ? s[0].toUpperCase() + s.slice(1) : s);
