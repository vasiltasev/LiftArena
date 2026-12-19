import type { ComponentType } from 'react';
import { Navigate, type RouteObject } from 'react-router';
import { PublicLayout } from '@/app/PublicLayout';
import { RouteError } from '@/app/RouteError';
import { RequireAuth } from '@/auth/RequireAuth';

/**
 * Every page of the web app. React Router's "data mode" (route objects + createBrowserRouter), not its framework mode:
 * the app is a static SPA on Cloudflare Pages, so server rendering and file-based routes would add nothing.
 *
 * Pages are lazy-loaded: each becomes its own JavaScript chunk, downloaded on first visit. A kiosk tablet never
 * downloads the dashboard, and a visitor of /g/{slug} never downloads either.
 */
const page = (load: () => Promise<{ default: ComponentType }>) => async () => ({ Component: (await load()).default });

export const routes: RouteObject[] = [
  {
    errorElement: <RouteError />,
    children: [
      {
        element: <PublicLayout />,
        children: [
          { index: true, lazy: page(() => import('@/pages/LandingPage')) },
          { path: 'g/:slug', lazy: page(() => import('@/pages/PublicGymPage')) },
          { path: 'sign-in', lazy: page(() => import('@/pages/auth/SignInPage')) },
          { path: 'register', lazy: page(() => import('@/pages/auth/RegisterPage')) },
          { path: 'check-inbox', lazy: page(() => import('@/pages/auth/CheckInboxPage')) },
          // The paths of the links in the account emails (Identity module, AccountEmailHandlers.cs).
          { path: 'confirm-email', lazy: page(() => import('@/pages/auth/ConfirmEmailPage')) },
          { path: 'forgot-password', lazy: page(() => import('@/pages/auth/ForgotPasswordPage')) },
          { path: 'reset-password', lazy: page(() => import('@/pages/auth/ResetPasswordPage')) },
          // The link in staff invitation emails (#26).
          { path: 'invitations/accept', lazy: page(() => import('@/pages/InvitationPage')) },
        ],
      },
      {
        element: <RequireAuth />,
        children: [
          // Signing the waiver on the web (#39): signed in, in the public frame.
          {
            element: <PublicLayout />,
            children: [{ path: 'g/:slug/waiver', lazy: page(() => import('@/pages/waiver/SignWaiverPage')) }],
          },
          // The reception's QR poster (#28): a bare A4 page for printing, no dashboard around it.
          { path: 'print/poster', lazy: page(() => import('@/pages/PosterPage')) },
          {
            // Onboarding wizard (#22): its own plain frame, outside the dashboard.
            path: 'setup',
            lazy: page(() => import('@/pages/setup/SetupLayout')),
            children: [
              { index: true, element: <Navigate to="new" replace /> },
              { path: 'new', lazy: page(() => import('@/pages/setup/CreateGymPage')) },
              { path: ':gymId/:step?', lazy: page(() => import('@/pages/setup/SetupWizard')) },
            ],
          },
          // The member web portal (#208): a member's own space, with a top navigation instead of the staff sidebar.
          {
            path: 'me',
            lazy: page(() => import('@/pages/portal/PortalLayout')),
            children: [
              { index: true, lazy: page(() => import('@/pages/portal/PortalHome')) },
              { path: 'schedule', lazy: page(() => import('@/pages/portal/PortalSchedule')) },
              { path: 'membership', lazy: page(() => import('@/pages/portal/PortalMembership')) },
              { path: 'check-in', lazy: page(() => import('@/pages/portal/PortalCheckIn')) },
              { path: 'workouts', lazy: page(() => import('@/pages/portal/PortalWorkouts')) },
              { path: 'messages', lazy: page(() => import('@/pages/portal/PortalMessages')) },
              { path: 'notifications', lazy: page(() => import('@/pages/dashboard/notifications/NotificationsPage')) },
              { path: 'account', lazy: page(() => import('@/pages/dashboard/account/AccountPage')) },
            ],
          },
          // LiftArena's own staff (#38, minimal): gyms and bank transfers. No gym frame around it.
          { path: 'admin', lazy: page(() => import('@/pages/admin/AdminPage')) },
          {
            path: 'dashboard',
            lazy: page(() => import('@/pages/dashboard/DashboardLayout')),
            children: [
              { index: true, lazy: page(() => import('@/pages/dashboard/DashboardHome')) },
              { path: 'account', lazy: page(() => import('@/pages/dashboard/account/AccountPage')) },
              { path: 'notifications', lazy: page(() => import('@/pages/dashboard/notifications/NotificationsPage')) },
              { path: 'staff', lazy: page(() => import('@/pages/dashboard/staff/StaffPage')) },
              { path: 'staff/timesheets', lazy: page(() => import('@/pages/dashboard/staff/TimesheetsPage')) },
              { path: 'staff/:gymUserId', lazy: page(() => import('@/pages/dashboard/staff/StaffDetailPage')) },
              { path: 'front-desk', lazy: page(() => import('@/pages/dashboard/front-desk/FrontDeskPage')) },
              { path: 'members', lazy: page(() => import('@/pages/dashboard/members/MembersPage')) },
              { path: 'members/:gymUserId', lazy: page(() => import('@/pages/dashboard/members/MemberDetailPage')) },
              { path: 'schedule', lazy: page(() => import('@/pages/dashboard/schedule/SchedulePage')) },
              { path: 'schedule/sessions/:sessionId', lazy: page(() => import('@/pages/dashboard/schedule/SessionPage')) },
              { path: 'catalog', lazy: page(() => import('@/pages/dashboard/catalog/CatalogPage')) },
              { path: 'audit-log', lazy: page(() => import('@/pages/dashboard/audit/AuditLogPage')) },
              { path: 'communication', lazy: page(() => import('@/pages/dashboard/communication/CommunicationPage')) },
              { path: 'sales', lazy: page(() => import('@/pages/dashboard/sales/SalesPage')) },
              { path: 'analytics', lazy: page(() => import('@/pages/dashboard/analytics/AnalyticsPage')) },
              {
                path: 'settings',
                lazy: page(() => import('@/pages/dashboard/settings/SettingsLayout')),
                children: [
                  { index: true, element: <Navigate to="general" replace /> },
                  { path: 'general', lazy: page(() => import('@/pages/dashboard/settings/GeneralPage')) },
                  { path: 'rules', lazy: page(() => import('@/pages/dashboard/settings/RulesPage')) },
                  { path: 'branding', lazy: page(() => import('@/pages/dashboard/settings/BrandingPage')) },
                  { path: 'waiver', lazy: page(() => import('@/pages/dashboard/settings/WaiverPage')) },
                  { path: 'kiosks', lazy: page(() => import('@/pages/dashboard/settings/KiosksPage')) },
                  { path: 'payments', lazy: page(() => import('@/pages/dashboard/settings/PaymentsPage')) },
                  { path: 'subscription', lazy: page(() => import('@/pages/dashboard/settings/SubscriptionPage')) },
                  { path: 'locations', lazy: page(() => import('@/pages/dashboard/settings/LocationsPage')) },
                  { path: 'spaces', lazy: page(() => import('@/pages/dashboard/settings/SpacesPage')) },
                ],
              },
              { path: ':section', lazy: page(() => import('@/pages/dashboard/DashboardPlaceholder')) },
            ],
          },
        ],
      },
      { path: 'kiosk', lazy: page(() => import('@/pages/KioskPage')) },
      { path: '*', lazy: page(() => import('@/pages/NotFoundPage')) },
    ],
  },
];
