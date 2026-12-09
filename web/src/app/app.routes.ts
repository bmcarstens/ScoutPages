import { Routes } from '@angular/router';
import { authGuard, unitGuard } from './core/auth';
import { adminHome } from './shared/admin-tabs';

export const routes: Routes = [
  // Multi-unit deployments: the public list of units and creating one.
  { path: 'privacy', loadComponent: () => import('./pages/privacy').then(m => m.PrivacyPage) },
  { path: 'terms', loadComponent: () => import('./pages/terms').then(m => m.TermsPage) },
  { path: 'license', loadComponent: () => import('./pages/license').then(m => m.LicensePage) },
  { path: 'units', loadComponent: () => import('./pages/units').then(m => m.UnitsPage) },
  { path: 'units/new', loadComponent: () => import('./pages/units').then(m => m.CreateUnitPage) },
  { path: '', canActivateChild: [unitGuard], children: [
  { path: '', loadComponent: () => import('./pages/home').then(m => m.HomePage) },
  { path: 'login', loadComponent: () => import('./pages/login').then(m => m.LoginPage) },
  { path: 'forgot-password', loadComponent: () => import('./pages/password-reset').then(m => m.ForgotPasswordPage) },
  { path: 'reset-password', loadComponent: () => import('./pages/password-reset').then(m => m.ResetPasswordPage) },
  { path: 'register', loadComponent: () => import('./pages/register').then(m => m.RegisterPage) },
  { path: 'confirm-email', loadComponent: () => import('./pages/confirm-email').then(m => m.ConfirmEmailPage) },
  { path: 'pages/:slug', loadComponent: () => import('./pages/page-view').then(m => m.PageViewPage) },
  // An event's check-in link: the check-in station without signing in (a locked-down computer at the sign-in table).
  { path: 'checkin/:token', loadComponent: () => import('./pages/event-checkin-kiosk').then(m => m.EventCheckinKioskPage) },
  { path: 'auth/callback', loadComponent: () => import('./pages/login').then(m => m.AuthCallbackPage) },
  {
    path: '', canActivate: [authGuard], children: [
      { path: 'events', loadComponent: () => import('./pages/events').then(m => m.EventsPage) },
      { path: 'events/new', loadComponent: () => import('./pages/event-edit').then(m => m.EventEditPage) },
      { path: 'events/:id', loadComponent: () => import('./pages/event-detail').then(m => m.EventDetailPage) },
      { path: 'events/:id/edit', loadComponent: () => import('./pages/event-edit').then(m => m.EventEditPage) },
      { path: 'events/:id/manage', loadComponent: () => import('./pages/event-manage').then(m => m.EventManagePage) },
      // The check-in station: its own window (see the event page's "Check-in station" button), without the menu.
      { path: 'events/:id/checkin', loadComponent: () => import('./pages/event-checkin-kiosk').then(m => m.EventCheckinKioskPage) },
      { path: 'events/:id/attendance', loadComponent: () => import('./pages/event-attendance').then(m => m.EventAttendancePage) },
      { path: 'events/:id/roster', loadComponent: () => import('./pages/event-roster').then(m => m.EventRosterPage) },
      { path: 'posts', loadComponent: () => import('./pages/posts').then(m => m.PostsPage) },
      { path: 'posts/new', loadComponent: () => import('./pages/post-edit').then(m => m.PostEditPage) },
      { path: 'posts/:id', loadComponent: () => import('./pages/posts').then(m => m.PostDetailPage) },
      { path: 'posts/:id/edit', loadComponent: () => import('./pages/post-edit').then(m => m.PostEditPage) },
      { path: 'documents', loadComponent: () => import('./pages/documents').then(m => m.DocumentsPage) },
      { path: 'lists', loadComponent: () => import('./pages/lists').then(m => m.ListsPage) },
      { path: 'email', loadComponent: () => import('./pages/email').then(m => m.EmailPage) },
      { path: 'help', loadComponent: () => import('./pages/help').then(m => m.HelpPage) },
      { path: 'help/:slug', loadComponent: () => import('./pages/help').then(m => m.HelpPage) },
      { path: 'invite', loadComponent: () => import('./pages/invite').then(m => m.InvitePage) },
      { path: 'members', loadComponent: () => import('./pages/members').then(m => m.MembersPage) },
      { path: 'people/:id', loadComponent: () => import('./pages/person').then(m => m.PersonPage) },
      { path: 'members/:id', loadComponent: () => import('./pages/member-detail').then(m => m.MemberDetailPage) },
      { path: 'profile', loadComponent: () => import('./pages/member-detail').then(m => m.MemberDetailPage) },
      { path: 'equipment', loadComponent: () => import('./pages/equipment').then(m => m.EquipmentPage) },
      { path: 'channels', loadComponent: () => import('./pages/channels').then(m => m.ChannelsPage) },
      { path: 'channels/:id', loadComponent: () => import('./pages/channel-detail').then(m => m.ChannelDetailPage) },
      // Admin: one page with a tab for each area, shown to the members who manage it (see shared/admin-tabs).
      { path: 'admin', pathMatch: 'full', canActivate: [adminHome], children: [] },
      { path: 'admin/unit', loadComponent: () => import('./pages/system').then(m => m.SystemPage), data: { section: 'unit' } },
      { path: 'admin/email', loadComponent: () => import('./pages/system').then(m => m.SystemPage), data: { section: 'email' } },
      { path: 'admin/tools', loadComponent: () => import('./pages/system').then(m => m.SystemPage), data: { section: 'tools' } },
      { path: 'admin/scoutbook', loadComponent: () => import('./pages/scoutbook-test').then(m => m.ScoutbookTestPage) },
      { path: 'admin/appearance', loadComponent: () => import('./pages/appearance').then(m => m.AppearancePage) },
      { path: 'admin/logs', loadComponent: () => import('./pages/audit-log').then(m => m.AuditLogPage) },
      { path: 'admin/environment', loadComponent: () => import('./pages/environment').then(m => m.EnvironmentPage) },
      { path: 'admin/positions', loadComponent: () => import('./pages/admin').then(m => m.AdminPage), data: { section: 'positions' } },
      { path: 'admin/ranks', loadComponent: () => import('./pages/admin').then(m => m.AdminPage), data: { section: 'ranks' } },
      { path: 'admin/health', loadComponent: () => import('./pages/admin').then(m => m.AdminPage), data: { section: 'health' } },
      // System Admin unit: every other unit, with sign-in as their System Managers (also an Admin tab).
      { path: 'manage-units', loadComponent: () => import('./pages/system-units').then(m => m.SystemUnitsPage) },
      // Earlier addresses (the System page before it joined Admin).
      { path: 'system', pathMatch: 'full', redirectTo: 'admin/unit' },
      { path: 'system/appearance', redirectTo: 'admin/appearance' },
      { path: 'system/logs', redirectTo: 'admin/logs' },
      { path: 'system/environment', redirectTo: 'admin/environment' },
      { path: 'system/units', redirectTo: 'manage-units' },
    ]
  },
  ] },
  { path: '**', redirectTo: '' }
];
