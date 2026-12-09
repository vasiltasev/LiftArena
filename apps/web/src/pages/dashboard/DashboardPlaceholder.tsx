import { useTranslation } from 'react-i18next';
import { useParams } from 'react-router';
import { laterSections, navItems } from './navigation';
import NotFoundPage from '../NotFoundPage';

/** Every sidebar section until its feature is built: the right title, an explanatory line. */
export default function DashboardPlaceholder() {
  const { t } = useTranslation();
  const { section } = useParams();
  const labelKey = navItems.find((candidate) => candidate.section === section)?.labelKey ?? laterSections[section ?? ''];

  if (!labelKey) {
    return <NotFoundPage />;
  }

  return (
    <div className="space-y-2">
      <h1 className="text-2xl font-bold">{t(labelKey)}</h1>
      <p className="text-muted-foreground">{t('dashboard.placeholder')}</p>
    </div>
  );
}
