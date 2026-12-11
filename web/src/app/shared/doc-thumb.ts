import { Component, DestroyRef, ElementRef, Injectable, afterNextRender, inject, input, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { fileIcon, isImage } from '../core/files';

/** The longest side of a preview, in pixels (big enough for a tile on the Documents page on sharp screens). */
const PREVIEW_PX = 480;
/** PDFs bigger than this aren't downloaded just for a preview (the icon shows instead). */
const MAX_PDF_BYTES = 15 * 1024 * 1024;

/**
 * Small previews of documents, kept for the session: images scaled down, and the first page of a PDF (drawn in the
 * browser with pdf.js, which loads only when a PDF preview is first needed). Other types have no preview.
 */
@Injectable({ providedIn: 'root' })
export class DocPreviews {
  private http = inject(HttpClient);
  private cache = new Map<number, Promise<string | null>>();
  private pdfjs?: Promise<typeof import('pdfjs-dist')>;

  static canPreview = (contentType?: string | null) => isImage(contentType) || contentType === 'application/pdf';

  /** A data URL for the document's preview, or null when it has none (or can't be opened). */
  get(id: number, contentType?: string | null): Promise<string | null> {
    if (!DocPreviews.canPreview(contentType)) return Promise.resolve(null);
    let p = this.cache.get(id);
    if (!p) {
      p = this.make(id, contentType!).catch(() => null);
      this.cache.set(id, p);
    }
    return p;
  }

  private async make(id: number, contentType: string) {
    const blob = await firstValueFrom(this.http.get(`/api/documents/${id}?inline=true`, { responseType: 'blob' }));
    if (contentType === 'application/pdf') return blob.size > MAX_PDF_BYTES ? null : this.pdfPage(blob);
    const bitmap = await createImageBitmap(blob);
    try { return draw(bitmap.width, bitmap.height, (ctx, w, h) => ctx.drawImage(bitmap, 0, 0, w, h)); }
    finally { bitmap.close(); }
  }

  private async pdfPage(blob: Blob) {
    this.pdfjs ??= import('pdfjs-dist').then(m => { m.GlobalWorkerOptions.workerSrc = '/pdf.worker.min.mjs'; return m; });
    const pdfjs = await this.pdfjs;
    const task = pdfjs.getDocument({ data: new Uint8Array(await blob.arrayBuffer()) });
    try {
      const doc = await task.promise;
      const page = await doc.getPage(1);
      const base = page.getViewport({ scale: 1 });
      const viewport = page.getViewport({ scale: PREVIEW_PX / Math.max(base.width, base.height) });
      const canvas = document.createElement('canvas');
      canvas.width = Math.ceil(viewport.width); canvas.height = Math.ceil(viewport.height);
      const ctx = canvas.getContext('2d')!;
      ctx.fillStyle = '#fff'; ctx.fillRect(0, 0, canvas.width, canvas.height);
      await page.render({ canvas, viewport }).promise;
      return canvas.toDataURL('image/jpeg', 0.85);
    } finally { task.destroy(); }
  }
}

/** Draws something scaled to fit the preview size and returns it as a WebP data URL (keeps transparency; PNG where WebP can't be made). */
function draw(width: number, height: number, paint: (ctx: CanvasRenderingContext2D, w: number, h: number) => void) {
  const scale = Math.min(1, PREVIEW_PX / Math.max(width, height));
  const canvas = document.createElement('canvas');
  canvas.width = Math.max(1, Math.round(width * scale)); canvas.height = Math.max(1, Math.round(height * scale));
  paint(canvas.getContext('2d')!, canvas.width, canvas.height);
  return canvas.toDataURL('image/webp', 0.85);
}

/**
 * A document's preview icon: a thumbnail of an image or of a PDF's first page, otherwise the file type's icon. Loads
 * when it scrolls into view.
 */
@Component({
  selector: 'app-doc-thumb',
  host: { '[style.width]': 'fill() ? "100%" : size() + "px"', '[style.height]': 'fill() ? "100%" : size() + "px"', '[class.fill]': 'fill()', 'aria-hidden': 'true' },
  template: `
  @if (src(); as s) { <img [src]="s" alt="" [class.page]="contentType() === 'application/pdf'"> }
  @else { <span class="icon" [style.font-size]="fill() ? '3.5rem' : size() * .6 + 'px'">{{ icon(contentType()) }}</span> }`,
  styles: `
    :host { display: inline-flex; align-items: center; justify-content: center; flex: 0 0 auto; vertical-align: middle;
      border-radius: 4px; overflow: hidden; background: var(--card); border: 1px solid var(--line); box-sizing: border-box; }
    img { width: 100%; height: 100%; object-fit: cover; display: block; }
    img.page { object-fit: contain; object-position: top; background: #fff; }
    .icon { line-height: 1; }
    :host(.fill) { border: 0; border-radius: 0; display: flex; padding: .5rem; }
    /* In a tile the whole preview shows, scaled to fit and centered. */
    :host(.fill) img, :host(.fill) img.page { object-fit: contain; object-position: center; background: none; }
    :host(.fill) img.page { width: auto; height: auto; max-width: 100%; max-height: 100%; margin: auto; background: #fff; box-shadow: 0 1px 4px rgba(0,0,0,.2); }
  `,
})
export class DocThumb {
  private previews = inject(DocPreviews);
  private host = inject(ElementRef<HTMLElement>);
  docId = input.required<number>();
  contentType = input<string | null | undefined>(null);
  /** Width and height, in pixels. */
  size = input(36);
  /** Fill the parent instead (tiles). */
  fill = input(false);
  src = signal<string | null>(null);
  icon = fileIcon;

  constructor() {
    const destroyRef = inject(DestroyRef);
    afterNextRender(() => {
      if (!DocPreviews.canPreview(this.contentType())) return;
      const load = () => this.previews.get(this.docId(), this.contentType()).then(s => this.src.set(s));
      if (typeof IntersectionObserver === 'undefined') { load(); return; }
      const io = new IntersectionObserver(entries => {
        if (entries.some(e => e.isIntersecting)) { io.disconnect(); load(); }
      }, { rootMargin: '200px' });
      io.observe(this.host.nativeElement);
      destroyRef.onDestroy(() => io.disconnect());
    });
  }
}
