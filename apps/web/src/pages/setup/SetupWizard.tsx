import { Check, Circle, Clock, Hourglass } from 'lucide-react';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, Navigate, useNavigate, useParams } from 'react-router';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import {
  applyStarterTemplate,
  getGetPlansQueryKey,
  getGetServicesQueryKey,
  skipStaffStep,
  useGetGym,
  useGetOnboarding,
  useGetServices,
  type OnboardingStepStatus,
} from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Notice } from '@/components/form';
import { Skeleton } from '@/components/Skeleton';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { setCurrentGym } from '@/gym/currentGym';
import { useGymAccess } from '@/gym/useGymAccess';
import { useGymBranding } from '@/gym/useGymBranding';
import BrandingPage from '@/pages/dashboard/settings/BrandingPage';
import { GymDetails } from '@/pages/dashboard/settings/GeneralPage';
import LocationsPage from '@/pages/dashboard/settings/LocationsPage';
import { WaiverEditor } from '@/pages/dashboard/settings/WaiverEditor';
import { OffersPanel } from '@/pages/dashboard/catalog/OffersPanel';
import { InviteForm, PendingInvitations } from '@/pages/dashboard/staff/InviteStaff';
import { cn } from 'cn';
import { isSetupStep, setupPath, setupSteps, statusOf, type SetupStep } from './steps';

/**
 * The onboarding wizard after the gym exists (#22): /setup/{gymId}/{step}. The gym in the URL becomes the dashboard's
 * current gym, so the steps can reuse the real settings pages (branding, locations) instead of copies of them. Every
 * step saves on its own, so the owner can leave and come back; the stepper shows the API's checklist state.
 */
export default function SetupWizard() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { gymId = '', step } = useParams();
  const access = useGymAccess();
  const onboarding = useGetOnboarding(gymId, { query: { enabled: access.gym?.gymId === gymId } });
  useGymBranding(access.gym?.gymId === gymId ? gymId : undefined);

  useEffect(() => setCurrentGym(gymId), [gymId]);

  // Branding or a location saved on the previous step: refresh the checklist when moving between steps.
  const { refetch } = onboarding;
  useEffect(() => {
    if (access.gym?.gymId === gymId) {
      void refetch();
    }
  }, [step, gymId, access.gym?.gymId, refetch]);

  if (!isSetupStep(step)) {
    return <Navigate to={setupPath(gymId, 'details')} replace />;
  }
  if (access.error) {
    return <ErrorMessage error={access.error} />;
  }
  if (access.isPending || access.gym?.gymId !== gymId) {
    return <Skeleton className="mx-auto h-96 max-w-5xl" />;
  }
  if (!access.can('Onboarding.Read')) {
    return <Navigate to="/dashboard" replace />; // only the Owner sets the gym up
  }

  const index = setupSteps.indexOf(step);
  const status = statusOf(onboarding.data?.steps, step);
  const previous = setupSteps[index - 1];
  const nextStep = setupSteps[index + 1];
  const goNext = () => void navigate(nextStep ? setupPath(gymId, nextStep) : '/dashboard');

  return (
    <div className="mx-auto grid max-w-5xl gap-6 lg:grid-cols-[15rem_1fr]">
      <nav aria-label={t('setup.title')} className="space-y-3">
        <div>
          <p className="font-heading text-lg font-bold">{access.gym.name}</p>
          <p className="text-sm text-muted-foreground">{t('setup.stepOf', { current: index + 1, total: setupSteps.length })}</p>
        </div>
        <ol className="flex gap-1 overflow-x-auto lg:flex-col">
          {setupSteps.map((key, i) => (
            <li key={key} className="shrink-0">
              <Link
                to={setupPath(gymId, key)}
                aria-current={key === step ? 'step' : undefined}
                className={cn(
                  'flex items-center gap-2 rounded-md px-3 py-2 text-sm outline-none focus-visible:ring-2 focus-visible:ring-ring',
                  key === step ? 'bg-muted font-semibold text-foreground' : 'text-muted-foreground hover:bg-muted hover:text-foreground',
                )}
              >
                <StepIcon status={statusOf(onboarding.data?.steps, key)} />
                <span>
                  {i + 1}. {t(`setup.steps.${key}`)}
                  {statusOf(onboarding.data?.steps, key) && (
                    <span className="sr-only">: {t(`setup.status.${statusOf(onboarding.data?.steps, key)}`)}</span>
                  )}
                </span>
              </Link>
            </li>
          ))}
        </ol>
      </nav>

      <div className="min-w-0 space-y-6">
        <StepContent step={step} gymId={gymId} gymName={access.gym.name} onSaved={goNext} />
        {step !== 'details' && (
          <div className="flex flex-wrap justify-between gap-2 border-t pt-4">
            <Button variant="ghost" onClick={() => previous && void navigate(setupPath(gymId, previous))}>
              {t('common.back')}
            </Button>
            <Button onClick={goNext}>{nextStep ? t(status === 'Todo' ? 'setup.skip' : 'setup.next') : t('setup.finish')}</Button>
          </div>
        )}
      </div>
    </div>
  );
}

function StepContent({ step, gymId, gymName, onSaved }: { step: SetupStep; gymId: string; gymName: string; onSaved: () => void }) {
  const { t } = useTranslation();
  switch (step) {
    case 'staff':
      return <StaffStep gymId={gymId} onSkipped={onSaved} />;
    case 'catalog':
      return <CatalogStep gymId={gymId} />;
    case 'waiver':
      return (
        <div className="space-y-4">
          <h1 className="font-heading text-2xl font-bold">{t('setup.steps.waiver')}</h1>
          <WaiverEditor onPublished={onSaved} />
        </div>
      );
    case 'details':
      return (
        <div className="space-y-4">
          <h1 className="font-heading text-2xl font-bold">{t('setup.steps.details')}</h1>
          <GymDetails onSaved={onSaved} submitLabel={t('setup.next')} />
        </div>
      );
    case 'branding':
      return <BrandingPage />;
    case 'location':
      return <LocationsPage />;
    default:
      return (
        <Card>
          <CardHeader>
            <CardTitle>
              <h1 className="font-heading text-2xl font-bold">{t(`setup.steps.${step}`)}</h1>
            </CardTitle>
          </CardHeader>
          <CardContent className="space-y-4">
            <Notice icon={<Hourglass />}>
              <p className="font-semibold">{t('setup.comingSoonTitle')}</p>
              <p>{t(`setup.comingSoon.${step}`, { gym: gymName })}</p>
            </Notice>
            <p className="text-sm text-muted-foreground">{t('setup.comingSoonHint')}</p>
          </CardContent>
        </Card>
      );
  }
}

/**
 * Step 4 (#31): start from the "Typical gym" template (one click, everything editable afterwards) or build the offers
 * from scratch. Once the gym has services, the step shows the offers to adjust right here.
 */
function CatalogStep({ gymId }: { gymId: string }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const services = useGetServices(gymId, undefined, { query: { enabled: Boolean(gymId) } });
  const gym = useGetGym(gymId, { query: { enabled: Boolean(gymId) } });
  const [scratch, setScratch] = useState(false);
  const template = useMutation({
    mutationFn: () => applyStarterTemplate(gymId),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: getGetServicesQueryKey(gymId) });
      void queryClient.invalidateQueries({ queryKey: getGetPlansQueryKey(gymId) });
    },
  });

  if (services.isPending) {
    return <Skeleton className="h-64 w-full" />;
  }
  const empty = services.data?.length === 0;
  return (
    <div className="space-y-4">
      <div className="space-y-1">
        <h1 className="font-heading text-2xl font-bold">{t('setup.steps.catalog')}</h1>
        <p className="text-sm text-muted-foreground">{t('setup.catalogHint')}</p>
      </div>
      {empty && !scratch ? (
        <Card>
          <CardHeader>
            <CardTitle>
              <h2 className="text-lg font-semibold">{t('setup.templateTitle')}</h2>
            </CardTitle>
          </CardHeader>
          <CardContent className="space-y-4">
            <p className="text-sm">{t('setup.templateBody')}</p>
            <ul className="list-disc space-y-1 pl-5 text-sm text-muted-foreground">
              {(['monthly', 'withTrainer', 'pt12', 'dayPass'] as const).map((key) => (
                <li key={key}>{t(`setup.templateOffers.${key}`)}</li>
              ))}
            </ul>
            {template.isError && <ErrorMessage error={template.error} />}
            <div className="flex flex-wrap gap-2">
              <Button disabled={template.isPending} onClick={() => template.mutate()}>
                {t('setup.useTemplate')}
              </Button>
              <Button variant="outline" onClick={() => setScratch(true)}>
                {t('setup.fromScratch')}
              </Button>
            </div>
          </CardContent>
        </Card>
      ) : (
        <>
          {empty && (
            <p className="text-sm">
              {t('setup.servicesFirst')}{' '}
              <Link to="/dashboard/catalog?tab=services" className="underline underline-offset-2">
                {t('catalog.tabs.services')}
              </Link>
            </p>
          )}
          {gym.data && <OffersPanel gymId={gymId} canManage />}
        </>
      )}
    </div>
  );
}

/** Step 7 (#26): invite people now, or say "no staff to invite" (remembered, so a solo gym's checklist can finish). */
function StaffStep({ gymId, onSkipped }: { gymId: string; onSkipped: () => void }) {
  const { t } = useTranslation();
  const skip = useMutation({ mutationFn: () => skipStaffStep(gymId), onSuccess: onSkipped });
  return (
    <Card>
      <CardHeader className="space-y-1">
        <CardTitle>
          <h1 className="font-heading text-2xl font-bold">{t('setup.steps.staff')}</h1>
        </CardTitle>
        <p className="text-sm text-muted-foreground">{t('setup.staffHint')}</p>
      </CardHeader>
      <CardContent className="space-y-6">
        <InviteForm />
        <PendingInvitations />
        <div className="border-t pt-4">
          <Button variant="outline" disabled={skip.isPending} onClick={() => skip.mutate()}>
            {t('setup.noStaff')}
          </Button>
        </div>
      </CardContent>
    </Card>
  );
}

/** Status as an icon plus (for screen readers) text: never colour alone. */
export function StepIcon({ status }: { status: OnboardingStepStatus | undefined }) {
  if (status === 'Done') {
    return <Check aria-hidden className="size-4 shrink-0 text-success-text" />;
  }
  if (status === 'ComingSoon') {
    return <Clock aria-hidden className="size-4 shrink-0 text-muted-foreground" />;
  }
  return <Circle aria-hidden className="size-4 shrink-0" />;
}
