import { Component, OnDestroy, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, errorText } from '../core/api';
import { SystemTabs } from '../shared/system-tabs';
import { BrandingService, brandColors, contrast, unitTypeColors } from '../core/branding';
import { UnitService } from '../core/unit';
import { userTypeOptions } from '../core/enums';

/** System Manager only: site title, logo and colors. Changes preview live across the app until saved or discarded. */
@Component({
  imports: [FormsModule, SystemTabs],
  template: `
  <h1>System</h1>
  <app-system-tabs active="appearance" />
  @if (err()) { <div class="error">{{ err() }}</div> }
  @if (msg()) { <div class="ok">{{ msg() }}</div> }
  <p class="muted small">Changes show across the site as you make them; nobody else sees them until you save.</p>

  <div class="grid">
    <div class="card">
      <h2 style="margin-top:0">Site title</h2>
      <label>Title <input [(ngModel)]="title" (ngModelChange)="preview()" maxlength="100" [placeholder]="b().defaultSiteName"></label>
      <p class="small muted">Shown in the header, the browser tab and emails. Blank uses "{{ b().defaultSiteName }}" (SITE_NAME).</p>

      <h2>Logo</h2>
      @if (logoShown(); as src) {
        <div style="background:var(--header-bg);padding:.6rem;border-radius:6px;display:inline-block"><img [src]="src" alt="Logo" style="max-height:64px;max-width:240px;display:block"></div>
      } @else { <p class="muted small">No logo: the header shows ⚜.</p> }
      <label>Upload <input type="file" accept="image/png,image/jpeg,image/gif,image/webp,image/svg+xml" (change)="pickLogo($any($event.target))"></label>
      @if (logoShown()) { <button class="small secondary" (click)="removeLogo()">Remove logo</button> }
      <p class="small muted">PNG, JPEG, GIF, WebP or SVG, up to 1 MB. It's also used as the browser tab icon.</p>
    </div>

    <div class="card">
      <h2 style="margin-top:0">Colors</h2>
      @for (c of colorDefs; track c.key) {
        <div class="row" style="align-items:center;margin-bottom:.3rem">
          <span style="flex:1 1 140px">{{ c.label }}</span>
          <input type="color" style="flex:0 0 48px;padding:2px;height:34px" [(ngModel)]="colors[c.key]" (ngModelChange)="preview()">
          <input style="flex:0 0 100px" [(ngModel)]="colors[c.key]" (ngModelChange)="preview()" maxlength="7" pattern="#[0-9a-fA-F]{6}">
          <a href="" class="small" style="flex:0 0 auto" [style.visibility]="colors[c.key] === typeDefault(c) ? 'hidden' : 'visible'"
             (click)="$event.preventDefault(); colors[c.key] = typeDefault(c); preview()">default</a>
        </div>
      }
      @for (w of warnings(); track w) { <div class="warn small">{{ w }}</div> }
    </div>

    <div class="card">
      <h2 style="margin-top:0">Features</h2>
      <label class="check"><input type="checkbox" [(ngModel)]="features.messaging" (ngModelChange)="dirty.set(true)">Messaging (chat channels)</label>
      @if (features.messaging) {
        <div style="margin:0 0 .5rem 1.6rem">
          <span class="small muted">For</span>
          @for (t of types; track t.value) {
            <label class="check"><input type="checkbox" [checked]="messagingFor(t.value)" (change)="toggleType(t.value)">{{ t.plural }}</label>
          }
          <p class="small muted" style="margin:.2rem 0 0">Members of an unchecked type don't see Messages and can't use it. Packs start with it off for Youth.</p>
        </div>
      }
      <label class="check"><input type="checkbox" [(ngModel)]="features.equipment" (ngModelChange)="dirty.set(true)">Equipment (gear and check-out)</label>
      <label class="check"><input type="checkbox" [(ngModel)]="features.healthUploads" (ngModelChange)="dirty.set(true)">Health form uploads</label>
      @if (!features.healthUploads) {
        <p class="small muted" style="margin:0 0 .5rem 1.6rem">Members still record which health form they completed and when, but don't upload the
          file. Forms already uploaded stay until they're removed. The health forms themselves are set up on the Admin page.</p>
      }
      <p class="small muted">Turning one off hides it from the menu and event pages and stops it on the server. Nothing is deleted;
        turning it back on brings everything back.</p>
    </div>

    <div class="card">
      <h2 style="margin-top:0">Sample</h2>
      <p>Body text with <a href="" (click)="$event.preventDefault()">a link</a>.</p>
      <p class="muted small">Secondary text, used for hints and dates.</p>
      <div class="actions"><button>Button</button><button class="secondary">Secondary</button><span class="badge green">Badge</span></div>
      <table style="margin-top:.6rem"><tr><th>Table</th><th>Header</th></tr><tr><td>Cell</td><td>Cell</td></tr></table>
    </div>
  </div>

  <div class="actions">
    <button (click)="save()" [disabled]="busy() || !dirty()">{{ busy() ? 'Saving…' : 'Save' }}</button>
    <button class="secondary" (click)="discard()" [disabled]="busy() || !dirty()">Discard changes</button>
    <button class="secondary" (click)="defaults()" [disabled]="busy()">Default colors</button>
  </div>`,
})
export class AppearancePage implements OnDestroy {
  private api = inject(Api);
  private brand = inject(BrandingService);
  private units = inject(UnitService);
  b = this.brand.branding;
  colorDefs = brandColors;
  title = '';
  colors: Record<string, string> = {};
  features = { messaging: true, equipment: true, messagingUserTypes: 31, healthUploads: true };
  types = userTypeOptions;
  /** Picked but not yet uploaded, or marked for removal. */
  logoFile: File | null = null; logoPreview: string | null = null; logoRemoved = false;
  err = signal(''); msg = signal(''); busy = signal(false);
  dirty = signal(false);

  async ngOnInit() {
    await this.brand.load();
    this.reset();
  }

  ngOnDestroy() {
    if (this.dirty()) this.brand.apply(); // leaving without saving: back to the saved look
    if (this.logoPreview) URL.revokeObjectURL(this.logoPreview);
  }

  private reset() {
    const b = this.b();
    this.title = b.customSiteName ?? '';
    this.colors = Object.fromEntries(brandColors.map(c => [c.key, b.colors[c.key] ?? c.default]));
    this.features = { messaging: b.features?.messaging !== false, equipment: b.features?.equipment !== false,
      messagingUserTypes: b.features?.messagingUserTypes ?? 31, healthUploads: b.features?.healthUploads !== false };
    this.clearPickedLogo();
    this.logoRemoved = false;
    this.dirty.set(false);
  }

  private clearPickedLogo() {
    if (this.logoPreview) URL.revokeObjectURL(this.logoPreview);
    this.logoFile = null; this.logoPreview = null;
  }

  logoShown = () => this.logoPreview ?? (this.logoRemoved ? null : this.b().logoUrl);

  /** Only colors that differ from the defaults are stored. */
  private changedColors() {
    return Object.fromEntries(brandColors.filter(c => /^#[0-9a-f]{6}$/i.test(this.colors[c.key]) && this.colors[c.key].toLowerCase() !== c.default)
      .map(c => [c.key, this.colors[c.key].toLowerCase()]));
  }

  preview() {
    this.msg.set('');
    this.dirty.set(true);
    this.brand.apply(this.changedColors(), this.title.trim() || this.b().defaultSiteName, this.logoShown());
  }

  pickLogo(input: HTMLInputElement) {
    const f = input.files?.[0];
    input.value = '';
    if (!f) return;
    if (f.size > 1024 * 1024) { this.err.set('The logo must be 1 MB or less.'); return; }
    this.err.set('');
    this.clearPickedLogo();
    this.logoFile = f; this.logoPreview = URL.createObjectURL(f); this.logoRemoved = false;
    this.preview();
  }

  removeLogo() { this.clearPickedLogo(); this.logoRemoved = true; this.preview(); }

  /** A color's default for this unit's type: green for a troop, blue and gold for a pack, burgundy for the Admin unit. */
  typeDefault(c: { key: string; default: string }) { return unitTypeColors(this.units.unit()?.unitType, this.units.unit()?.isSystemAdmin)[c.key] ?? c.default; }
  defaults() { this.colors = Object.fromEntries(brandColors.map(c => [c.key, this.typeDefault(c)])); this.preview(); }

  messagingFor(t: number) { return (this.features.messagingUserTypes & t) !== 0; }
  toggleType(t: number) { this.features.messagingUserTypes ^= t; this.dirty.set(true); }

  discard() { this.brand.apply(); this.reset(); }

  /** Pairs that must stay readable (WCAG AA asks for 4.5:1 for normal text). */
  warnings() {
    const c = this.colors, valid = (k: string) => /^#[0-9a-f]{6}$/i.test(c[k]);
    const pairs: [string, string, string][] = [
      ['headerText', 'headerBackground', 'Header text on the header'], ['buttonText', 'button', 'Button text on buttons'],
      ['text', 'background', 'Text on the page background'], ['text', 'card', 'Text on cards'],
      ['link', 'card', 'Links on cards'], ['mutedText', 'card', 'Secondary text on cards'],
    ];
    return pairs.filter(([f, bg]) => valid(f) && valid(bg) && contrast(c[f], c[bg]) < 4.5)
      .map(([f, bg, name]) => `${name} is hard to read (contrast ${contrast(c[f], c[bg]).toFixed(1)}:1; aim for 4.5:1).`);
  }

  async save() {
    this.busy.set(true); this.err.set(''); this.msg.set('');
    try {
      await this.api.put('/api/branding', { siteName: this.title.trim() || null, colors: this.changedColors(), features: this.features });
      if (this.logoFile) await this.api.upload('/api/branding/logo', this.logoFile);
      else if (this.logoRemoved) await this.api.delete('/api/branding/logo');
      await this.brand.load();
      this.reset();
      this.msg.set('Appearance saved.');
    } catch (e) { this.err.set(errorText(e)); }
    finally { this.busy.set(false); }
  }
}
