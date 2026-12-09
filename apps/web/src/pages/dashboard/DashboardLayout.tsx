import { Dumbbell, Lock, LogOut } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Link, NavLink, Outlet, useNavigate } from 'react-router';
import { useGetBranding } from '@liftarena/shared/api';
import { useSignOut } from '@/auth/useAuth';
import { LanguageSwitcher } from '@/components/LanguageSwitcher';
import { ThemeToggle } from '@/components/ThemeToggle';
import { Button } from '@/components/ui/button';
import { GymSwitcher } from '@/gym/GymSwitcher';
import { useGymAccess } from '@/gym/useGymAccess';
import { useGymBranding } from '@/gym/useGymBranding';
import { cn } from 'cn';
import { navItems } from './navigation';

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
        <nav aria-label={t('nav.mainNavigation')} className="flex flex-col gap-0.5 px-3 pb-4">
          {navItems.map(({ section, labelKey, Icon }) => (
            <NavLink
              key={labelKey}
              to={section ? `/dashboard/${section}` : '/dashboard'}
              end={section === null}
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
      </aside>

      <div className="flex min-w-0 flex-1 flex-col">
        <header className="flex flex-wrap items-center justify-between gap-2 border-b bg-surface px-4 py-3 sm:px-6">
          <div className="min-w-0">
            <GymSwitcher />
          </div>
          <div className="flex items-center gap-2">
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
        <main className="flex-1 p-4 sm:p-6">
          {access.readOnly && (
            <div role="status" className="mb-4 flex gap-3 rounded-lg border border-warning bg-warning-subtle p-4 text-warning-text">
              <Lock aria-hidden className="mt-0.5 size-5 shrink-0" />
              <div>
                <p className="font-semibold">{t('dashboard.readOnlyTitle')}</p>
                <p className="text-sm">{t('dashboard.readOnlyBody')}</p>
              </div>
            </div>
          )}
          <Outlet />
        </main>
      </div>
    </div>
  );
}
