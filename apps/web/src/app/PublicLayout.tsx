import { Dumbbell } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Link, Outlet } from 'react-router';
import { LanguageSwitcher } from '@/components/LanguageSwitcher';
import { ThemeToggle } from '@/components/ThemeToggle';
import { Button } from '@/components/ui/button';
import { useIsSignedIn } from '@/auth/useAuth';

/** Header for pages anyone can open: landing, public gym pages, sign-in. */
export function PublicLayout() {
  const { t } = useTranslation();
  const signedIn = useIsSignedIn();

  return (
    <div className="flex min-h-dvh flex-col">
      <header className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2 border-b bg-surface px-4 py-3 sm:px-6">
        <Link to="/" className="flex items-center gap-2 font-heading text-lg font-bold">
          <Dumbbell aria-hidden className="size-5 text-primary" />
          {t('common.appName')}
        </Link>
        <div className="flex flex-wrap items-center justify-end gap-2">
          <LanguageSwitcher />
          <ThemeToggle />
          {/* A button, not brand-coloured link text: in dark mode the brand colour is only guaranteed 3:1 (icons). */}
          <Button variant="outline" size="sm" asChild>
            {signedIn ? <Link to="/dashboard">{t('landing.openDashboard')}</Link> : <Link to="/sign-in">{t('common.signIn')}</Link>}
          </Button>
        </div>
      </header>
      <main className="flex-1">
        <Outlet />
      </main>
    </div>
  );
}
