import { Component, computed, inject, input } from '@angular/core';
import { APP_BASE_HREF } from '@angular/common';
import qrcode from 'qrcode-generator';

/**
 * A QR code for an event: scanning it opens the event (and, when members can check themselves in, its check-in).
 * Shown in a dialog to print or download, e.g. for a sign-in table.
 */
@Component({
  selector: 'app-event-qr',
  template: `
  <button type="button" class="btn secondary small" (click)="dlg.showModal()">QR code</button>
  <dialog #dlg class="card" style="max-width:420px;width:95vw;padding:1rem;text-align:center">
    <h2 style="margin-top:0">{{ title() }}</h2>
    <img [src]="image()" [alt]="'QR code for ' + title()" style="width:100%;max-width:320px;image-rendering:pixelated">
    <p class="small">Scan to open this event{{ checkIn() ? ' and check in' : '' }}.</p>
    <p class="small muted" style="word-break:break-all">{{ url() }}</p>
    <div class="actions" style="justify-content:center">
      <button type="button" (click)="print()">Print</button>
      <a class="btn secondary" [href]="image()" [download]="'event-' + eventId() + '-qr.gif'">Download</a>
      <button type="button" class="secondary" (click)="dlg.close()">Close</button>
    </div>
  </dialog>`,
})
export class EventQr {
  private base = inject(APP_BASE_HREF, { optional: true }) ?? '/';
  eventId = input.required<number>();
  title = input('');
  /** Members can check themselves in: the link opens the check-in. */
  checkIn = input(false);

  /** The event's address on this site (with the unit's /slug/ when the site uses one). */
  url = computed(() => `${location.origin}${this.base.replace(/\/?$/, '/')}events/${this.eventId()}${this.checkIn() ? '?checkin=1' : ''}`);
  image = computed(() => {
    const qr = qrcode(0, 'M');
    qr.addData(this.url());
    qr.make();
    return qr.createDataURL(8, 4);
  });

  /** Prints just the code and the event's title (for a sign-in table). */
  print() {
    const w = window.open('', '_blank', 'width=600,height=700');
    if (!w) return;
    const esc = (s: string) => s.replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]!));
    w.document.write(`<!doctype html><title>${esc(this.title())}</title><body style="font-family:system-ui,sans-serif;text-align:center;padding:2rem">
      <h1>${esc(this.title())}</h1><img src="${this.image()}" style="width:80%;max-width:420px;image-rendering:pixelated">
      <p style="font-size:1.2rem">Scan to open this event${this.checkIn() ? ' and check in' : ''}.</p>
      <p style="color:#666;word-break:break-all">${esc(this.url())}</p></body>`);
    w.document.close();
    setTimeout(() => { w.focus(); w.print(); }, 300);
  }
}
