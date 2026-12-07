import type { ComponentType } from 'react';
import type { RouteObject } from 'react-router';
import { PublicLayout } from '@/app/PublicLayout';
import { RouteError } from '@/app/RouteError';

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
          { path: 'sign-in', lazy: page(() => import('@/pages/SignInPage')) },
        ],
      },
      {
        path: 'dashboard',
        lazy: page(() => import('@/pages/dashboard/DashboardLayout')),
        children: [
          { index: true, lazy: page(() => import('@/pages/dashboard/DashboardHome')) },
          { path: ':section', lazy: page(() => import('@/pages/dashboard/DashboardPlaceholder')) },
        ],
      },
      { path: 'kiosk', lazy: page(() => import('@/pages/KioskPage')) },
      { path: '*', lazy: page(() => import('@/pages/NotFoundPage')) },
    ],
  },
];
