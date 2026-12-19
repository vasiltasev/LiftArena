import { Dumbbell, Lock, LogOut, Menu, X } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, NavLink, Outlet, useNavigate } from 'react-router';
import { useGetBranding, useGetMyGyms } from '@liftarena/shared/api';
import { useSignOut } from '@/auth/useAuth';
import { DemoBanner } from '@/demo/demo';
import { LanguageSwitcher } from '@/components/LanguageSwitcher';
import { ThemeToggle } from '@/components/ThemeToggle';
import { Button } from '@/components/ui/button';
import { GymSwitcher } from '@/gym/GymSwitcher';
import { useGymAccess } from '@/gym/useGymAccess';
import { useGymBranding } from '@/gym/useGymBranding';
import { cn } from 'cn';
import { NotificationBell } from '@/notifications/NotificationBell';
import { navItems, type NavItem } from './navigation';

/**
 * Dashboard shell for owners, managers and front desk: sidebar + top bar (gym switcher, language, theme, sign out) +
 * page. Only reachable signed in (RequireAuth in routes.tsx). Mobile menu comes with real pages.
 */
export default function DashboardLayout() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const signOut = useSignOut();
  const access = useGymAccess();
  useGymBranding(access.gym?.gymId);
  const logo = useGetBranding(access.gym?.gymId ?? '', { query: { enabled: Boolean(access.gym) } }).data?.logoUrl;
  const [menuOpen, setMenuOpen] = useState(false);
  // Staff who also train somewhere get a way to their own member portal (#208).
  const memberSomewhere = (useGetMyGyms().data ?? []).some((g) => g.myStatus === 'Active' && g.roles.includes('Member'));
  const visibleItems = navItems.filter((item) => !item.permission || access.can(item.permission));

  return (
    <div className="flex min-h-dvh">
      <aside className="hidden w-60 shrink-0 flex-col border-r bg-surface md:flex">
        <Link to="/" className="flex items-center gap-2 px-5 py-4 font-heading text-lg font-bold">
          {/* White-label: the gym's logo when it has one (#23), otherwise LiftArena's mark. */}
          {logo && access.gym ? (
            <img src={logo} alt={access.gym.name} className="max-h-10 max-w-full object-contain" />
          ) : (
            <>
              <Dumbbell aria-hidden className="size-5 text-primary" />
              {t('common.appName')}
            </>
          )}
        </Link>
        <MainNav items={visibleItems} />
      </aside>

      <div className="flex min-w-0 flex-1 flex-col">
        <header className="flex flex-wrap items-center justify-between gap-2 border-b bg-surface px-4 py-3 sm:px-6">
          <div className="flex min-w-0 items-center gap-2">
            <Button
              variant="ghost"
              size="sm"
              className="md:hidden"
              aria-expanded={menuOpen}
              aria-controls="phone-menu"
              onClick={() => setMenuOpen(!menuOpen)}
            >
              {menuOpen ? <X aria-hidden /> : <Menu aria-hidden />}
              <span className="sr-only">{t('common.openMenu')}</span>
            </Button>
            <GymSwitcher />
          </div>
          <div className="flex items-center gap-2">
            {memberSomewhere && (
              <Button variant="ghost" size="sm" asChild>
                <Link to="/me">{t('portal.myMembership')}</Link>
              </Button>
            )}
            <NotificationBell gymId={access.gym?.gymId} />
            <LanguageSwitcher />
            <ThemeToggle />
            <Button
              variant="ghost"
              size="sm"
              onClick={() => {
                void signOut().then(() => navigate('/', { replace: true }));
              }}
            >
              <LogOut aria-hidden />
              {t('common.signOut')}
            </Button>
          </div>
        </header>
        {menuOpen && (
          <div id="phone-menu" className="border-b bg-surface py-2 md:hidden">
            <MainNav items={visibleItems} onNavigate={() => setMenuOpen(false)} />
          </div>
        )}
        <main className="flex-1 p-4 sm:p-6">
          <DemoBanner />
          {access.readOnly && (
            <div role="status" className="mb-4 flex gap-3 rounded-lg border border-warning bg-warning-subtle p-4 text-warning-text">
              <Lock aria-hidden className="mt-0.5 size-5 shrink-0" />
              <div>
                <p className="font-semibold">{t('dashboard.readOnlyTitle')}</p>
                <p className="text-sm">{t('dashboard.readOnlyBody')}</p>
                {access.can('Billing.Manage') && (
                  <Link to="/dashboard/settings/subscription" className="mt-1 inline-block text-sm font-medium underline">
                    {t('dashboard.choosePlan')}
                  </Link>
                )}
              </div>
            </div>
          )}
          <Outlet />
        </main>
      </div>
    </div>
  );
}

/** The menu, in the sidebar on wide screens and under the top bar on phones. */
function MainNav({ items, onNavigate }: { items: NavItem[]; onNavigate?: () => void }) {
  const { t } = useTranslation();
  return (
    <nav aria-label={t('nav.mainNavigation')} className="flex flex-col gap-0.5 px-3 pb-4 md:pb-4">
      {items.map(({ section, labelKey, Icon }) => (
        <NavLink
          key={labelKey}
          to={section ? `/dashboard/${section}` : '/dashboard'}
          end={section === null}
          onClick={onNavigate}
          className={({ isActive }) =>
            cn(
              'flex items-center gap-3 rounded-md px-3 py-2 text-sm font-medium outline-none focus-visible:ring-2 focus-visible:ring-ring',
              isActive ? 'bg-muted text-foreground' : 'text-muted-foreground hover:bg-muted hover:text-foreground',
            )
          }
        >
          {/* Active item: brand-coloured icon plus the muted background, so it isn't marked by colour alone. */}
          {({ isActive }) => (
            <>
              <Icon aria-hidden className={cn('size-4', isActive && 'text-primary')} />
              {t(labelKey)}
            </>
          )}
        </NavLink>
      ))}
    </nav>
  );
}
