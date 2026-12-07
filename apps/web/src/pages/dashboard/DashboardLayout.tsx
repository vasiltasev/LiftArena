import { Dumbbell } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Link, NavLink, Outlet } from 'react-router';
import { LanguageSwitcher } from '@/components/LanguageSwitcher';
import { ThemeToggle } from '@/components/ThemeToggle';
import { cn } from 'cn';
import { navItems } from './navigation';

/** Dashboard shell for owners, managers and front desk: sidebar + top bar + page. Mobile menu comes with real pages. */
export default function DashboardLayout() {
  const { t } = useTranslation();

  return (
    <div className="flex min-h-dvh">
      <aside className="hidden w-60 shrink-0 flex-col border-r bg-surface md:flex">
        <Link to="/" className="flex items-center gap-2 px-5 py-4 font-heading text-lg font-bold">
          <Dumbbell aria-hidden className="size-5 text-primary" />
          {t('common.appName')}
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
        <header className="flex items-center justify-end gap-2 border-b bg-surface px-4 py-3 sm:px-6">
          <LanguageSwitcher />
          <ThemeToggle />
        </header>
        <main className="flex-1 p-4 sm:p-6">
          <Outlet />
        </main>
      </div>
    </div>
  );
}
