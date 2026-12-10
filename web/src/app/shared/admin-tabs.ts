import { Component, computed, inject, input } from '@angular/core';
import { CanActivateFn, Router, RouterLink } from '@angular/router';
import { Auth } from '../core/auth';
import { Roles } from '../core/enums';
import { UnitService } from '../core/unit';
import { unitTypeInfo } from '../core/unit-types';

export type AdminTab = 'unit' | 'appearance' | 'email' | 'positions' | 'ranks' | 'health' | 'logs' | 'tools' | 'scoutbook' | 'environment' | 'units';

/**
 * The Admin page's tabs, each for the members who manage it: the unit's settings, look, email, logs and tools for System
 * Managers; groups, positions, ranks, awards, roles and health forms for User Managers. "Environment" (how the server is
 * set up) is for the unit that runs the site: the System Admin unit in a multi-unit deployment, the one unit otherwise.
 * "Units" is only for the System Admin unit.
 */
export function adminTabs(auth: Auth, units: UnitService): { key: AdminTab; label: string; link: string }[] {
  const sm = auth.has(Roles.SystemManager), um = auth.has(Roles.UserManager);
  const operator = !units.multi || !!units.unit()?.isSystemAdmin;
  const tabs: { key: AdminTab; label: string; link: string; show: boolean }[] = [
    { key: 'unit', label: 'Unit', link: '/admin/unit', show: sm },
    { key: 'appearance', label: 'Appearance', link: '/admin/appearance', show: sm },
    { key: 'email', label: 'Email', link: '/admin/email', show: sm },
    { key: 'positions', label: 'Groups & positions', link: '/admin/positions', show: um },
    { key: 'ranks', label: 'Ranks & awards', link: '/admin/ranks', show: um },
    { key: 'health', label: 'Health forms', link: '/admin/health', show: um },
    { key: 'logs', label: 'Logs', link: '/admin/logs', show: sm },
    { key: 'tools', label: 'Tools', link: '/admin/tools', show: sm },
    // Scoutbook sync: for unit types that have it (packs and troops).
    { key: 'scoutbook', label: 'Scoutbook', link: '/admin/scoutbook', show: (sm || um) && unitTypeInfo(units.unit()?.unitType).features.scoutbookSync },
    { key: 'environment', label: 'Environment', link: '/admin/environment', show: sm && operator },
    { key: 'units', label: 'Units', link: '/manage-units', show: sm && units.multi && !!units.unit()?.isSystemAdmin },
  ];
  return tabs.filter(t => t.show).map(({ key, label, link }) => ({ key, label, link }));
}

/** /admin opens the first tab this member has; members without any go home. */
export const adminHome: CanActivateFn = () => {
  const tabs = adminTabs(inject(Auth), inject(UnitService));
  return inject(Router).parseUrl(tabs[0]?.link ?? '/');
};

@Component({
  selector: 'app-admin-tabs',
  imports: [RouterLink],
  template: `
  <h1>Admin</h1>
  <nav class="tabs">
    @for (t of tabs(); track t.key) { <a [routerLink]="t.link" [class.active]="active() === t.key">{{ t.label }}</a> }
  </nav>`,
})
export class AdminTabs {
  private units = inject(UnitService);
  private auth = inject(Auth);
  active = input.required<AdminTab>();
  tabs = computed(() => adminTabs(this.auth, this.units));
}
