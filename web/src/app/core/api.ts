import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { isPreviewable } from './files';

@Injectable({ providedIn: 'root' })
export class Api {
  private http = inject(HttpClient);
  get<T = any>(url: string, params?: Record<string, any>) { return firstValueFrom(this.http.get<T>(url, { params: clean(params) })); }
  post<T = any>(url: string, body: any = {}, headers?: Record<string, string>) { return firstValueFrom(this.http.post<T>(url, body, headers ? { headers } : {})); }
  put<T = any>(url: string, body: any = {}, headers?: Record<string, string>) { return firstValueFrom(this.http.put<T>(url, body, headers ? { headers } : {})); }
  delete<T = any>(url: string, headers?: Record<string, string>) { return firstValueFrom(this.http.delete<T>(url, headers ? { headers } : {})); }
  upload<T = any>(url: string, file: File, fields: Record<string, any> = {}, method: 'POST' | 'PUT' = 'POST') {
    const fd = new FormData();
    fd.append('file', file, file.name);
    Object.entries(fields).forEach(([k, v]) => v !== null && v !== undefined && fd.append(k, String(v)));
    return firstValueFrom(this.http.request<T>(method, url, { body: fd }));
  }
  /** Downloads an authenticated file (the API needs the bearer token, so plain links won't work). */
  async download(url: string, open = false, headers?: Record<string, string>) {
    const resp = await firstValueFrom(this.http.get(url, { responseType: 'blob', observe: 'response', headers }));
    const blob = resp.body!;
    const name = /filename\*?=(?:UTF-8'')?"?([^";]+)/i.exec(resp.headers.get('content-disposition') ?? '')?.[1] ?? 'download';
    const href = URL.createObjectURL(blob);
    if (open) { window.open(href, '_blank'); setTimeout(() => URL.revokeObjectURL(href), 60000); return; }
    const a = document.createElement('a');
    a.href = href; a.download = decodeURIComponent(name); a.click();
    setTimeout(() => URL.revokeObjectURL(href), 10000);
  }
  /** Opens a document: images and PDFs in a popup window, everything else downloads. */
  openDocument(id: number, contentType?: string | null) {
    return isPreviewable(contentType) ? this.view(`/api/documents/${id}?inline=true`) : this.download(`/api/documents/${id}`);
  }

  /**
   * Shows an authenticated file in a popup when it's an image or PDF, otherwise downloads it. The popup is opened
   * before the request so browsers count it as a user action and don't block it.
   */
  async view(url: string, headers?: Record<string, string>) {
    // Centered over this window, and no bigger than the screen.
    const w = Math.min(960, screen.availWidth - 40), h = Math.min(800, screen.availHeight - 60);
    const left = Math.max(0, Math.round(window.screenX + (window.outerWidth - w) / 2));
    const top = Math.max(0, Math.round(window.screenY + (window.outerHeight - h) / 2));
    const popup = window.open('', '_blank', `popup,width=${w},height=${h},left=${left},top=${top}`);
    try {
      const resp = await firstValueFrom(this.http.get(url, { responseType: 'blob', observe: 'response', headers }));
      const blob = resp.body!;
      if (!isPreviewable(blob.type)) {
        popup?.close();
        const name = /filename\*?=(?:UTF-8'')?"?([^";]+)/i.exec(resp.headers.get('content-disposition') ?? '')?.[1] ?? 'download';
        return this.save(blob, decodeURIComponent(name));
      }
      const href = URL.createObjectURL(blob);
      if (popup) popup.location.href = href; else window.open(href, '_blank');
      setTimeout(() => URL.revokeObjectURL(href), 10 * 60_000);
    } catch (e) { popup?.close(); throw e; }
  }

  private save(blob: Blob, name: string) {
    const href = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = href; a.download = name; a.click();
    setTimeout(() => URL.revokeObjectURL(href), 10000);
  }

  /** Object URL for an image the API serves (sent with the sign-in, if any). */
  async blobUrl(url: string) {
    const blob = await firstValueFrom(this.http.get(url, { responseType: 'blob' }));
    return URL.createObjectURL(blob);
  }

  /** Object URL for an image document (profile photos, message photos). */
  async imageUrl(docId: number) {
    const blob = await firstValueFrom(this.http.get(`/api/documents/${docId}?inline=true`, { responseType: 'blob' }));
    return URL.createObjectURL(blob);
  }
}

export function errorText(e: unknown): string {
  if (e instanceof HttpErrorResponse) {
    const b = e.error;
    if (b && typeof b === 'object') {
      if (b.error) return b.error;
      if (b.errors) return Object.values(b.errors).flat().join(' ');
      if (b.title) return b.title;
    }
    if (e.status === 403) return "You don't have permission to do that.";
    // The API answered but has no such endpoint: usually an API that's older than the web app (restart it).
    if (e.status === 405) return "The server doesn't support this yet. If the site was just updated, restart the API.";
    if (e.status === 0) return 'Cannot reach the server.';
    return e.message;
  }
  return String(e);
}

function clean(p?: Record<string, any>) {
  if (!p) return undefined;
  const out: Record<string, any> = {};
  for (const [k, v] of Object.entries(p)) if (v !== undefined && v !== null && v !== '') out[k] = v;
  return out;
}
