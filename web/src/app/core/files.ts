/** Mirrors ScoutPages.Core.Models.FileTypes on the server (which is what actually enforces it). */

/** For <input type="file" accept>: the document types members can upload. */
export const acceptDocuments = '.pdf,.doc,.docx,.xls,.xlsx,.ppt,.pptx,.odt,.ods,.odp,.rtf,.txt,.csv,.jpg,.jpeg,.png,.gif,.webp,.heic';
/** Images browsers can show inline. */
export const acceptImages = '.jpg,.jpeg,.png,.gif,.webp';

export const isImage = (contentType?: string | null) =>
  contentType === 'image/jpeg' || contentType === 'image/png' || contentType === 'image/gif' || contentType === 'image/webp';

/** Images and PDFs open in a popup; everything else downloads. */
export const isPreviewable = (contentType?: string | null) => isImage(contentType) || contentType === 'application/pdf';

/** An attached document as the API returns it (some payloads call the id `documentId`). */
export interface Attachment { id?: number; documentId?: number; title?: string | null; fileName?: string | null; contentType?: string | null; }
export const attachmentId = (a: Attachment) => (a.id ?? a.documentId)!;

export function fileIcon(contentType?: string | null) {
  if (!contentType) return '📎';
  if (contentType === 'application/pdf') return '📕';
  if (contentType.includes('word') || contentType.includes('opendocument.text') || contentType === 'application/rtf' || contentType === 'text/plain') return '📄';
  if (contentType.includes('sheet') || contentType.includes('excel') || contentType === 'text/csv') return '📊';
  if (contentType.includes('presentation') || contentType.includes('powerpoint')) return '📽';
  if (contentType.startsWith('image/')) return '🖼';
  return '📎';
}

const SMALL_WORDS = new Set(['a', 'an', 'the', 'and', 'but', 'or', 'nor', 'for', 'so', 'yet', 'as', 'at', 'by', 'in', 'of', 'off', 'on', 'per',
  'to', 'up', 'via', 'vs', 'with', 'from', 'into', 'onto', 'over', 'than']);

/**
 * A readable title from a file's name, as the server makes it (ScoutPages.Api.Services.DocumentTitles):
 * "permission_slip-WINTER2026.pdf" → "Permission Slip WINTER 2026", "summerCampPacketForScouts.pdf" → "Summer Camp Packet for Scouts".
 */
export function titleFromFileName(fileName: string): string {
  let name = (fileName.split(/[\\/]/).pop() ?? '').replace(/\.[^.]*$/, '').trim();
  if (!name) return 'Document';
  if (name.includes('%')) { try { name = decodeURIComponent(name); } catch { /* keep it */ } }
  if (!name.includes(' ')) name = name.replace(/-/g, ' ');
  name = name.replace(/[_.+]/g, ' ')
    .replace(/(\p{Ll})(\p{Lu})/gu, '$1 $2')
    .replace(/(\p{Lu})(\p{Lu}\p{Ll})/gu, '$1 $2')
    .replace(/(\p{L}{2,})(\d{2,})/gu, '$1 $2')
    .replace(/(\d{2,})(\p{L}{2,})/gu, '$1 $2');
  const words = name.trim().split(/\s+/).filter(Boolean);
  if (!words.length) return 'Document';
  const shouting = !/\p{Ll}/u.test(name) && words.length > 1;
  return words.map((raw, i) => {
    const w = shouting ? raw.toLowerCase() : raw;
    const edge = i === 0 || i === words.length - 1;
    return !edge && SMALL_WORDS.has(w.toLowerCase()) ? w.toLowerCase() : w[0].toUpperCase() + w.slice(1);
  }).join(' ').slice(0, 200).trim();
}
