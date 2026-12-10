/** datetime-local <-> ISO helpers (inputs are in the browser's local time zone; the API stores UTC). */
export const toLocal = (iso?: string | null) => {
  if (!iso) return '';
  const d = parseUtc(iso);
  return new Date(d.getTime() - d.getTimezoneOffset() * 60000).toISOString().slice(0, 16);
};
export const toIso = (local: string) => (local ? new Date(local).toISOString() : null);

/** A date from the API (UTC, with or without the trailing Z). */
const parseUtc = (iso: string) => new Date(iso.endsWith('Z') || iso.includes('+') ? iso : iso + 'Z');

/** Under way: it has started and hasn't ended yet. */
export const isHappeningNow = (e: { startDateTime?: string | null; endDateTime?: string | null }, now = Date.now()) =>
  !!e.startDateTime && !!e.endDateTime && parseUtc(e.startDateTime).getTime() <= now && now < parseUtc(e.endDateTime).getTime();

/**
 * Published, but outside its show-on / hide-after dates: members and visitors don't see it yet (or any more). Only
 * editors get it, and it's shown like a draft with a dashed border.
 */
export const isScheduled = (x: { isPublished?: boolean; isVisible?: boolean } | null | undefined) =>
  !!x && x.isPublished !== false && x.isVisible === false;

/** "Shows Mar 3, 9:00 AM" (not yet) or "Hidden since Mar 3, 9:00 AM" (past its hide-after date). */
export function scheduleLabel(x: { showOn?: string | null; hideAfter?: string | null }): string {
  const fmt = (iso: string) => parseUtc(iso).toLocaleString(undefined, { month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit' });
  if (x.showOn && parseUtc(x.showOn).getTime() > Date.now()) return `Shows ${fmt(x.showOn)}`;
  return x.hideAfter ? `Hidden since ${fmt(x.hideAfter)}` : 'Not visible';
}
