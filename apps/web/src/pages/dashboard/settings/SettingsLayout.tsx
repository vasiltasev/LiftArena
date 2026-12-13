import { useTranslation } from 'react-i18next';
import { NavLink, Outlet } from 'react-router';
import { cn } from 'cn';

/** Settings sub-pages (design/screens.md). More join as their issues are built: payments, waiver. */
const pages = [
  { path: 'general', labelKey: 'settings.general' },
  { path: 'rules', labelKey: 'settings.rules' },
  { path: 'branding', labelKey: 'settings.branding' },
  { path: 'waiver', labelKey: 'waiver.settingsTitle' },
  { path: 'locations', labelKey: 'settings.locations' },
  { path: 'spaces', labelKey: 'spaces.title' },
  { path: 'kiosks', labelKey: 'kiosks.title' },
  { path: 'payments', labelKey: 'payments.title' },
  { path: 'subscription', labelKey: 'subscription.title' },
] as const;

export default function SettingsLayout() {
  const { t } = useTranslation();
  return (
    <div className="space-y-6">
      <nav aria-label={t('settings.title')} className="mx-auto flex max-w-4xl flex-wrap gap-1 border-b">
        {pages.map(({ path, labelKey }) => (
          <NavLink
            key={path}
            to={path}
            className={({ isActive }) =>
              cn(
                '-mb-px border-b-2 px-3 py-2 text-sm font-medium outline-none focus-visible:ring-2 focus-visible:ring-ring',
                isActive ? 'border-primary text-foreground' : 'border-transparent text-muted-foreground hover:text-foreground',
              )
            }
          >
            {t(labelKey)}
          </NavLink>
        ))}
      </nav>
      <Outlet />
    </div>
  );
}
