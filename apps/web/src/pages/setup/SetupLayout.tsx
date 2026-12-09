import { Dumbbell } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Link, Outlet } from 'react-router';
import { LanguageSwitcher } from '@/components/LanguageSwitcher';
import { ThemeToggle } from '@/components/ThemeToggle';

/**
 * A plain frame for the onboarding wizard: no dashboard sidebar, because a brand-new owner has nothing to navigate to
 * yet and the wizard should have their full attention. Signed-in only (RequireAuth in routes.tsx).
 */
export default function SetupLayout() {
  const { t } = useTranslation();
  return (
    <div className="flex min-h-dvh flex-col bg-canvas">
      <header className="flex items-center justify-between gap-2 border-b bg-surface px-4 py-3 sm:px-6">
        <Link to="/dashboard" className="flex items-center gap-2 font-heading text-lg font-bold">
          <Dumbbell aria-hidden className="size-5 text-primary" />
          {t('common.appName')}
        </Link>
        <div className="flex items-center gap-2">
          <LanguageSwitcher />
          <ThemeToggle />
        </div>
      </header>
      <main className="flex-1 px-4 py-6 sm:px-6">
        <Outlet />
      </main>
    </div>
  );
}
