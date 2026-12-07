import { Component, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Auth } from '../core/auth';
import { UnitService } from '../core/unit';

/**
 * The System page's tabs. "Environment" (how the server is set up) is for the unit that runs the site: the System Admin
 * unit in a multi-unit deployment, the one unit otherwise. "Units" is only for the System Admin unit.
 */
@Component({
  selector: 'app-system-tabs',
  imports: [RouterLink],
  template: `
  <nav class="tabs">
    <a routerLink="/system" [class.active]="active() === 'settings'">Settings & tools</a>
    <a routerLink="/system/appearance" [class.active]="active() === 'appearance'">Appearance</a>
    <a routerLink="/system/logs" [class.active]="active() === 'logs'">Logs</a>
    @if (!units.multi || units.unit()?.isSystemAdmin) { <a routerLink="/system/environment" [class.active]="active() === 'environment'">Environment</a> }
    @if (units.multi && units.unit()?.isSystemAdmin) { <a routerLink="/manage-units" [class.active]="active() === 'units'">Units</a> }
  </nav>`,
})
export class SystemTabs {
  units = inject(UnitService);
  auth = inject(Auth);
  active = input.required<'settings' | 'appearance' | 'logs' | 'environment' | 'units'>();
}
