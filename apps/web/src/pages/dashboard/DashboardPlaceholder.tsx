import { useTranslation } from 'react-i18next';
import { useParams } from 'react-router';
import { navItems } from './navigation';
import NotFoundPage from '../NotFoundPage';

/** Every sidebar section until its feature is built: the right title, an explanatory line. */
export default function DashboardPlaceholder() {
  const { t } = useTranslation();
  const { section } = useParams();
  const item = navItems.find((candidate) => candidate.section === section);

  if (!item) {
    return <NotFoundPage />;
  }

  return (
    <div className="space-y-2">
      <h1 className="text-2xl font-bold">{t(item.labelKey)}</h1>
      <p className="text-muted-foreground">{t('dashboard.placeholder')}</p>
    </div>
  );
}
