import { useTranslation } from 'react-i18next';
import { Navigate } from 'react-router';
import { useGymAccess } from '@/gym/useGymAccess';
import { Badge } from '@/components/ui/badge';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { SetupChecklist } from './SetupChecklist';

/** Placeholder home. The badges double as a quick visual check of the status colours in both modes. */
export default function DashboardHome() {
  const { t } = useTranslation();
  const access = useGymAccess();

  // Front desk staff land on the Front desk page (design/screens.md); people who also manage keep the home page.
  if (!access.isPending && access.can('CheckIns.Scan') && !access.can('Settings.Manage')) {
    return <Navigate to="/dashboard/front-desk" replace />;
  }

  return (
    <div className="space-y-6">
      <h1 className="text-2xl font-bold">{t('dashboard.title')}</h1>
      <SetupChecklist />
      <Card>
        <CardHeader>
          <CardTitle>{t('common.appName')}</CardTitle>
        </CardHeader>
        <CardContent className="space-y-4">
          <p className="text-muted-foreground">{t('dashboard.placeholder')}</p>
          <div className="flex flex-wrap gap-2">
            <Badge variant="success">success</Badge>
            <Badge variant="warning">warning</Badge>
            <Badge variant="danger">danger</Badge>
            <Badge variant="info">info</Badge>
            <Badge variant="neutral">neutral</Badge>
            <Badge variant="brand">brand</Badge>
          </div>
        </CardContent>
      </Card>
    </div>
  );
}
