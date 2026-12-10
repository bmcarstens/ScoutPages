import { Injectable, computed, inject, signal } from '@angular/core';
import { Api } from './api';
import { unitTypeInfo } from './unit-types';

export interface Branding {
  siteName: string;
  /** Title set on Admin > Appearance (null = SITE_NAME). */
  customSiteName: string | null;
  defaultSiteName: string;
  colors: Record<string, string>;
  logoUrl: string | null;
  /** Turned on/off on Admin > Unit (all on by default). */
  features?: { messaging: boolean; equipment: boolean; messagingUserTypes?: number; healthUploads?: boolean };
  /** What the unit calls a member's ID (Admin > Unit; Scoutbook ID by default for packs and troops). */
  memberIdLabel?: string;
  customMemberIdLabel?: string | null;
  defaultMemberIdLabel?: string;
  /** A link to another site in the user menu (Admin > Unit; Scoutbook by default for packs and troops). */
  externalLink?: { label: string; url: string } | null;
  externalLinkSetting?: 'default' | 'none' | 'custom';
  /** The unit's other links (Admin > Unit), after the link to another site. */
  menuLinks?: { label: string; url: string }[];
  /** Everything in the user menu's Links section, in order. */
  links?: { label: string; url: string }[];
  defaultExternalLink?: { label: string; url: string } | null;
}

/** Burgundy: the System Admin unit's colors (keep in sync with BrandingStore.AdminColors). */
export const adminColors: Record<string, string> = {
  headerBackground: '#6d1a36', button: '#7b1e3c', background: '#f7f1f2', text: '#2a1a1f',
  mutedText: '#6e5d63', link: '#8c2343', border: '#e0d0d5',
};

/**
 * A unit's default colors over the site defaults: its type's (blue and gold for a pack, none for a troop's green),
 * burgundy for the System Admin unit.
 */
export const unitTypeColors = (unitType: number | undefined, systemAdmin = false): Record<string, string> =>
  systemAdmin || unitType === 3 ? adminColors : unitTypeInfo(unitType).colors ?? {};

/** Brandable colors: key stored by the API, CSS variable in styles.scss, default value and label. */

export const brandColors = [
  { key: 'headerBackground', cssVar: '--header-bg', default: '#2f5d3a', label: 'Header background' },
  { key: 'headerText', cssVar: '--header-text', default: '#ffffff', label: 'Header text' },
  { key: 'button', cssVar: '--button-bg', default: '#2f5d3a', label: 'Buttons' },
  { key: 'buttonText', cssVar: '--button-text', default: '#ffffff', label: 'Button text' },
  { key: 'background', cssVar: '--bg', default: '#f4efe4', label: 'Page background' },
  { key: 'card', cssVar: '--card', default: '#ffffff', label: 'Cards & tables' },
  { key: 'text', cssVar: '--ink', default: '#1f2a22', label: 'Text' },
  { key: 'mutedText', cssVar: '--muted', default: '#66706a', label: 'Secondary text' },
  { key: 'link', cssVar: '--link', default: '#3f7a4d', label: 'Links' },
  { key: 'border', cssVar: '--line', default: '#d9d4c7', label: 'Borders' },
] as const;

/** WCAG contrast ratio between two #rrggbb colors (1 to 21). */
export function contrast(a: string, b: string): number {
  const lum = (hex: string) => {
    const [r, g, bl] = [1, 3, 5].map(i => parseInt(hex.slice(i, i + 2), 16) / 255)
      .map(c => c <= 0.03928 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4);
    return 0.2126 * r + 0.7152 * g + 0.0722 * bl;
  };
  const [hi, lo] = [lum(a), lum(b)].sort((x, y) => y - x);
  return (hi + 0.05) / (lo + 0.05);
}

/** Site title, logo and colors, applied to the whole app. */
@Injectable({ providedIn: 'root' })
export class BrandingService {
  private api = inject(Api);
  readonly branding = signal<Branding>({ siteName: 'ScoutPages', customSiteName: null, defaultSiteName: 'ScoutPages', colors: {}, logoUrl: null });
  /** Unsaved title/logo from Admin > Appearance, shown in the header while editing. */
  readonly preview = signal<{ siteName: string; logoUrl: string | null } | null>(null);
  /** What the header shows. */
  readonly shown = computed(() => this.preview() ?? this.branding());
  readonly messagingEnabled = computed(() => this.branding().features?.messaging !== false);
  readonly equipmentEnabled = computed(() => this.branding().features?.equipment !== false);
  /** The unit collects health form files (off: members only record the form type and date). */
  readonly healthUploadsEnabled = computed(() => this.branding().features?.healthUploads !== false);
  /** What the unit calls a member's ID: Scoutbook ID (packs and troops) unless changed on Admin > Unit. */
  readonly memberIdLabel = computed(() => this.branding().memberIdLabel || 'Member ID');
  /** The user menu's link to another site, if the unit has one. */
  readonly externalLink = computed(() => this.branding().externalLink ?? null);
  /** The user menu's Links section: the link to another site, then the unit's other links. */
  readonly links = computed(() => this.branding().links ?? (this.branding().externalLink ? [this.branding().externalLink!] : []));
  /** Messaging is on and turned on for this member type (members without a type always have it). */
  messagingFor(userType: number | undefined) {
    const types = this.branding().features?.messagingUserTypes ?? 31;
    return this.messagingEnabled() && (!userType || (types & userType) !== 0);
  }

  async load() {
    try { this.branding.set(await this.api.get<Branding>('/api/branding')); } catch { /* keep defaults */ }
    this.apply();
    return this.branding();
  }

  /** Applies the saved branding, or a preview of unsaved colors/title/logo. */
  apply(colors = this.branding().colors, siteName = this.branding().siteName, logoUrl = this.branding().logoUrl) {
    const root = document.documentElement.style;
    this.preview.set(siteName === this.branding().siteName && logoUrl === this.branding().logoUrl ? null : { siteName, logoUrl });
    for (const c of brandColors) {
      const v = colors[c.key];
      if (v) root.setProperty(c.cssVar, v); else root.removeProperty(c.cssVar);
    }
    document.title = siteName;
    // The tab and home-screen icon: the unit's logo, else the site's blue and gold fleur-de-lis.
    for (const rel of ['icon', 'apple-touch-icon']) {
      let link = document.querySelector<HTMLLinkElement>(`link[rel="${rel}"]`);
      if (!link) { link = document.createElement('link'); link.rel = rel; document.head.appendChild(link); }
      link.removeAttribute('type');
      link.href = logoUrl ?? (rel === 'icon' ? defaultIcon : defaultTouchIcon);
    }
  }
}

/** The tab icon of a unit without a logo (web/public, also favicon.ico for browsers that ask for it themselves). */
export const defaultIcon = '/favicon.png';
export const defaultTouchIcon = '/apple-touch-icon.png';

/**
 * A unit without an uploaded logo in the Switch unit menu: ⚜ (the header's default logo) in the unit's header text color
 * on its header background, so units look different there. U+FE0E asks for the plain glyph rather than a color emoji,
 * so the fill applies.
 */
export function defaultFavicon(background: string, foreground: string) {
  const svg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64"><rect width="64" height="64" rx="12" fill="${background}"/>`
    + `<text x="32" y="34" font-size="48" text-anchor="middle" dominant-baseline="central" fill="${foreground}"`
    + ` font-family="'Segoe UI Symbol','Apple Symbols','Noto Sans Symbols 2','DejaVu Sans',sans-serif">⚜︎</text></svg>`;
  return 'data:image/svg+xml,' + encodeURIComponent(svg);
}
