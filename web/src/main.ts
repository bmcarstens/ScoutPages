import { APP_BASE_HREF } from '@angular/common';
import { bootstrapApplication } from '@angular/platform-browser';
import { appConfig } from './app/app.config';
import { App } from './app/app';
import { UNIT_CONTEXT, resolveUnit } from './app/core/unit';
import { loadUnitTypes } from './app/core/unit-types';

// Which unit this page is for comes first: with /troop-12/... addresses the router works under /troop-12/.
// The unit types (names, words, colors) load alongside.
Promise.all([resolveUnit(), loadUnitTypes()]).then(([ctx]) => {
  // Multi-unit: opening a unit's own address (troop-12.example.org or /troop-12/) while signed out lands on its
  // sign-in page. Only on arrival: the site title still leads to the unit's public home page. The site's front page (an
  // address naming no unit: the System Admin unit's home) stays public, and so does a unit chosen on the units page
  // (?from=units: its public home page; the marker is dropped from the address).
  const root = ctx.pathSlug ? `/${ctx.pathSlug}` : '';
  const atRoot = location.pathname === root || location.pathname === root + '/';
  const params = new URLSearchParams(location.search);
  const fromUnits = params.get('from') === 'units';
  if (fromUnits) {
    params.delete('from');
    history.replaceState(null, '', location.pathname + (params.size ? `?${params}` : '') + location.hash);
  }
  if (ctx.mode === 'multi' && ctx.unit && !ctx.isDefault && !fromUnits && !localStorage.getItem('sp.token') && atRoot)
    history.replaceState(null, '', `${root}/login${location.search}`);
  return bootstrapApplication(App, {
    ...appConfig,
    providers: [
      ...appConfig.providers,
      { provide: UNIT_CONTEXT, useValue: ctx },
      { provide: APP_BASE_HREF, useValue: ctx.pathSlug ? `/${ctx.pathSlug}/` : '/' },
    ],
  });
}).catch((err) => console.error(err));
