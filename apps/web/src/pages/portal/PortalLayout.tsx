import { CalendarDays, CreditCard, Dumbbell, Home, LayoutDashboard, LogOut, MessageSquare, QrCode, User } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Link, NavLink, Outlet, useNavigate } from 'react-router';
import { useGetMyGyms } from '@liftarena/shared/api';
import { useSignOut } from '@/auth/useAuth';
import { LanguageSwitcher } from '@/components/LanguageSwitcher';
import { ThemeToggle } from '@/components/ThemeToggle';
import { Button } from '@/components/ui/button';
import { DemoBanner } from '@/demo/demo';
import { worksAtDesk } from '@/gym/currentGym';
import { NotificationBell } from '@/notifications/NotificationBell';
import { setPortalGym, usePortalBranding, usePortalGym } from '@/portal/usePortalGym';
import { cn } from 'cn';

const items = [
  { to: '/me', label: 'portal.nav.home', icon: Home, end: true },
  { to: '/me/schedule', label: 'portal.nav.schedule', icon: CalendarDays },
  { to: '/me/membership', label: 'portal.nav.membership', icon: CreditCard },
  { to: '/me/check-in', label: 'portal.nav.checkIn', icon: QrCode },
  { to: '/me/workouts', label: 'portal.nav.workouts', icon: Dumbbell },
  { to: '/me/messages', label: 'portal.nav.messages', icon: MessageSquare },
] as const;

/**
 * The member web portal (#208, mockups P5): a member's own space with a top navigation instead of the staff sidebar,
 * in their gym's brand. People who also work at a gym get a "Dashboard" link; the dashboard has "My membership" back.
 * Without a gym as a member there's nothing to show yet, so the page says how to join one.
 */
export default function PortalLayout() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const signOut = useSignOut();
  const { gym, memberGyms, isPending } = usePortalGym();
  const gyms = useGetMyGyms();
  const staff = (gyms.data ?? []).some(worksAtDesk);
  usePortalBranding(gym?.slug);

  return (
    <div className="flex min-h-dvh flex-col">
      <header className="border-b bg-surface">
        <div className="mx-auto flex max-w-6xl flex-wrap items-center justify-between gap-2 px-4 py-3 sm:px-6">
          <div className="flex items-center gap-2">
            <Link to="/me" className="font-heading text-lg font-bold">
              {gym?.name ?? t('common.appName')}
            </Link>
            {memberGyms.length > 1 && (
              <select
                aria-label={t('account.switchGym')}
                className="rounded-md border border-input bg-background px-2 py-1 text-sm"
                value={gym?.gymId}
                onChange={(e) => setPortalGym(e.target.value)}
              >
                {memberGyms.map((g) => (
                  <option key={g.gymId} value={g.gymId}>
                    {g.name}
                  </option>
                ))}
              </select>
            )}
          </div>
          <div className="flex items-center gap-1">
            {staff && (
              <Button variant="ghost" size="sm" asChild>
                <Link to="/dashboard">
                  <LayoutDashboard aria-hidden />
                  <span className="hidden sm:inline">{t('portal.dashboard')}</span>
                </Link>
              </Button>
            )}
            <NotificationBell gymId={gym?.gymId} allHref="/me/notifications" />
            <Button variant="ghost" size="sm" asChild>
              <Link to="/me/account" aria-label={t('nav.account')}>
                <User aria-hidden />
              </Link>
            </Button>
            <LanguageSwitcher />
            <ThemeToggle />
            <Button variant="ghost" size="sm" onClick={() => void signOut().then(() => navigate('/', { replace: true }))}>
              <LogOut aria-hidden />
              <span className="hidden sm:inline">{t('common.signOut')}</span>
            </Button>
          </div>
        </div>
        <nav aria-label={t('portal.nav.label')} className="mx-auto flex max-w-6xl gap-1 overflow-x-auto px-2 sm:px-4">
          {items.map(({ to, label, icon: Icon, ...rest }) => (
            <NavLink
              key={to}
              to={to}
              end={'end' in rest}
              className={({ isActive }) =>
                cn('flex shrink-0 items-center gap-2 border-b-2 px-3 py-2 text-sm font-medium', isActive ? 'border-primary text-foreground' : 'border-transparent text-muted-foreground hover:text-foreground')
              }
            >
              <Icon aria-hidden className="size-4" />
              {t(label)}
            </NavLink>
          ))}
        </nav>
      </header>
      <main className="mx-auto w-full max-w-6xl flex-1 p-4 sm:p-6">
        <DemoBanner />
        {!isPending && !gym ? (
          <div className="mx-auto max-w-lg space-y-3 py-16 text-center">
            <h1 className="font-heading text-2xl font-bold">{t('portal.noGymTitle')}</h1>
            <p className="text-muted-foreground">{t('portal.noGymBody')}</p>
          </div>
        ) : (
          <Outlet />
        )}
      </main>
    </div>
  );
}
