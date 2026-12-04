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
