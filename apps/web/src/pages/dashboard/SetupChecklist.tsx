import { ArrowRight } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useGetOnboarding } from '@liftarena/shared/api';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { useGymAccess } from '@/gym/useGymAccess';
import { StepIcon } from '@/pages/setup/SetupWizard';
import { setupPath, setupSteps } from '@/pages/setup/steps';

/**
 * The owner's setup checklist on the dashboard home (#22). Hidden for other roles (the API refuses them anyway) and
 * once every step that exists today is done. "Continue" opens the first step still to do.
 */
export function SetupChecklist() {
  const { t } = useTranslation();
  const access = useGymAccess();
  const gymId = access.gym?.gymId ?? '';
  const canSee = access.can('Onboarding.Read');
  const onboarding = useGetOnboarding(gymId, { query: { enabled: Boolean(gymId) && canSee } });

  if (!canSee || !onboarding.data || onboarding.data.completed) {
    return null;
  }

  const steps = onboarding.data.steps;
  const firstTodo = setupSteps.find((key) => steps.find((s) => s.key === key)?.status === 'Todo') ?? 'details';

  return (
    <Card>
      <CardHeader className="space-y-1">
        <CardTitle>
          <h2 className="text-lg font-semibold">{t('setup.checklistTitle', { gym: access.gym?.name })}</h2>
        </CardTitle>
        <p className="text-sm text-muted-foreground">{t('setup.checklistHint')}</p>
      </CardHeader>
      <CardContent className="space-y-4">
        <ul className="divide-y">
          {setupSteps.map((key) => {
            const status = steps.find((s) => s.key === key)?.status;
            return (
              <li key={key} className="flex items-center justify-between gap-3 py-2">
                <Link to={setupPath(gymId, key)} className="flex items-center gap-2 text-sm hover:underline">
                  <StepIcon status={status} />
                  {t(`setup.steps.${key}`)}
                </Link>
                {status && <Badge variant={status === 'Done' ? 'success' : status === 'Todo' ? 'warning' : 'neutral'}>{t(`setup.status.${status}`)}</Badge>}
              </li>
            );
          })}
        </ul>
        <Button asChild>
          <Link to={setupPath(gymId, firstTodo)}>
            {t('setup.continue')}
            <ArrowRight aria-hidden />
          </Link>
        </Button>
      </CardContent>
    </Card>
  );
}
