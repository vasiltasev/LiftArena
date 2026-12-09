import { zodResolver } from '@hookform/resolvers/zod';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { CircleCheck, Smartphone } from 'lucide-react';
import { useMemo, useState } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useSearchParams } from 'react-router';
import {
  ApiError,
  acceptInvitation,
  getGetMyGymsQueryKey,
  login,
  previewInvitation,
  useGetMe,
  type AcceptInvitationResponse,
  type InvitationPreviewResponse,
} from '@liftarena/shared/api';
import type { Language } from '@liftarena/shared/i18n';
import { registerSchema, toApiPersonalDetails } from '@liftarena/shared/validation';
import { deviceName } from '@/auth/deviceName';
import { signIn, useIsSignedIn, useSignOut } from '@/auth/useAuth';
import { ErrorMessage } from '@/components/ErrorMessage';
import { applyFieldErrors, Notice } from '@/components/form';
import { Skeleton } from '@/components/Skeleton';
import { Button } from '@/components/ui/button';
import { dashboardRoles, setCurrentGym } from '@/gym/currentGym';
import { AuthCard } from './auth/AuthCard';
import { registerFields, RegisterFields, type RegisterForm } from './auth/RegisterFields';

/**
 * The link in a staff invitation email (#26): /invitations/accept?token=…. Shows what the invitation is for, then:
 * signed in with the invited address → one button; an account exists but isn't signed in → sign in first (and come
 * back here); no account → create it on this page (already confirmed: opening the link proved the inbox).
 */
export default function InvitationPage() {
  const { t } = useTranslation();
  const [params] = useSearchParams();
  const token = params.get('token') ?? '';
  const [accepted, setAccepted] = useState<AcceptInvitationResponse | null>(null);
  // A POST, but it only reads: useQuery caches it and doesn't run it twice in StrictMode.
  const preview = useQuery({ queryKey: ['invitation-preview', token], queryFn: () => previewInvitation({ token }), enabled: Boolean(token), retry: false });

  return (
    <AuthCard title={t('invitation.title')} description={preview.data ? t('invitation.subtitle', { gym: preview.data.gymName }) : ''} wide>
      {!token && <ErrorMessage error={new ApiError(404, { code: 'tenancy.invitation_invalid' })} />}
      {preview.isPending && token && <Skeleton className="h-40 w-full" />}
      {preview.isError && <ErrorMessage error={preview.error} />}
      {accepted && <Accepted result={accepted} />}
      {preview.data && !accepted && <Invitation token={token} invitation={preview.data} onAccepted={setAccepted} />}
    </AuthCard>
  );
}

function Invitation({ token, invitation, onAccepted }: { token: string; invitation: InvitationPreviewResponse; onAccepted: (r: AcceptInvitationResponse) => void }) {
  const { t } = useTranslation();
  const signedIn = useIsSignedIn();
  const here = `/invitations/accept?token=${encodeURIComponent(token)}`;

  return (
    <div className="space-y-6">
      <dl className="grid gap-3 rounded-lg border p-4 text-sm sm:grid-cols-2">
        <div>
          <dt className="text-muted-foreground">{t('staff.role')}</dt>
          <dd className="font-medium">{t(`account.roles.${invitation.role}`)}</dd>
        </div>
        <div>
          <dt className="text-muted-foreground">{t('auth.email')}</dt>
          <dd className="font-medium break-all">{invitation.email}</dd>
        </div>
        {invitation.locationNames.length > 0 && (
          <div className="sm:col-span-2">
            <dt className="text-muted-foreground">{t('staff.locations')}</dt>
            <dd className="font-medium">{invitation.locationNames.join(', ')}</dd>
          </div>
        )}
      </dl>
      {signedIn ? (
        <AcceptSignedIn token={token} invitation={invitation} onAccepted={onAccepted} />
      ) : invitation.accountExists ? (
        <div className="space-y-3">
          <p className="text-sm text-muted-foreground">{t('invitation.signInFirst')}</p>
          <Button asChild className="w-full">
            <Link to={`/sign-in?next=${encodeURIComponent(here)}`}>{t('invitation.signInToAccept')}</Link>
          </Button>
        </div>
      ) : (
        <CreateAccountAndAccept token={token} invitation={invitation} onAccepted={onAccepted} />
      )}
    </div>
  );
}

function AcceptSignedIn({ token, invitation, onAccepted }: { token: string; invitation: InvitationPreviewResponse; onAccepted: (r: AcceptInvitationResponse) => void }) {
  const { t } = useTranslation();
  const me = useGetMe();
  const signOut = useSignOut();
  const queryClient = useQueryClient();
  const accept = useMutation({
    mutationFn: () => acceptInvitation({ token }),
    meta: { handlesErrors: true },
    onSuccess: async (result) => {
      setCurrentGym(result.gymId);
      await queryClient.invalidateQueries({ queryKey: getGetMyGymsQueryKey() });
      onAccepted(result);
    },
  });

  if (me.isPending) {
    return <Skeleton className="h-10 w-full" />;
  }
  if (me.data && me.data.email.toLowerCase() !== invitation.email) {
    return (
      <div className="space-y-3">
        <p className="text-sm">{t('invitation.otherAccount', { email: me.data.email, invited: invitation.email })}</p>
        <Button variant="outline" className="w-full" onClick={() => void signOut()}>
          {t('common.signOut')}
        </Button>
      </div>
    );
  }
  return (
    <div className="space-y-3">
      {accept.isError && <ErrorMessage error={accept.error} />}
      <Button className="w-full" disabled={accept.isPending} onClick={() => accept.mutate()}>
        {t('invitation.accept')}
      </Button>
    </div>
  );
}

function CreateAccountAndAccept({ token, invitation, onAccepted }: { token: string; invitation: InvitationPreviewResponse; onAccepted: (r: AcceptInvitationResponse) => void }) {
  const { t, i18n } = useTranslation();
  const queryClient = useQueryClient();
  const [failure, setFailure] = useState<unknown>(null);
  const schema = useMemo(() => registerSchema(), []);
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<RegisterForm>({
    resolver: zodResolver(schema),
    defaultValues: {
      email: invitation.email,
      password: '',
      firstName: '',
      lastName: '',
      phoneNumber: '+389',
      dateOfBirth: '',
      gender: '' as RegisterForm['gender'],
      preferredLanguage: i18n.language as Language,
      emergencyContactName: '',
      emergencyContactPhone: '',
    },
  });

  const onSubmit = handleSubmit(async (values) => {
    setFailure(null);
    try {
      const result = await acceptInvitation({ token, password: values.password, ...toApiPersonalDetails(values) });
      // The account exists and is confirmed: sign in with what was just typed.
      signIn(await login({ email: invitation.email, password: values.password, deviceName: deviceName() }));
      setCurrentGym(result.gymId);
      await queryClient.invalidateQueries({ queryKey: getGetMyGymsQueryKey() });
      onAccepted(result);
    } catch (error) {
      if (!applyFieldErrors(error, setError, registerFields)) {
        setFailure(error);
      }
    }
  });

  return (
    <form onSubmit={onSubmit} noValidate className="space-y-8">
      <p className="text-sm text-muted-foreground">{t('invitation.createAccount')}</p>
      {failure !== null && <ErrorMessage error={failure} />}
      <RegisterFields register={register} errors={errors} emailReadOnly />
      <Button type="submit" className="w-full" disabled={isSubmitting}>
        {t('invitation.createAndAccept')}
      </Button>
    </form>
  );
}

/** Desk roles continue in the dashboard; trainers and specialists work in the mobile app. */
function Accepted({ result }: { result: AcceptInvitationResponse }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const usesDashboard = result.roles.some((role) => (dashboardRoles as readonly string[]).includes(role));
  return (
    <div className="space-y-4">
      <Notice icon={<CircleCheck />} tone="success">
        <p className="font-semibold">{t('invitation.welcome', { gym: result.gymName })}</p>
      </Notice>
      {usesDashboard ? (
        <Button className="w-full" onClick={() => void navigate('/dashboard', { replace: true })}>
          {t('invitation.openDashboard')}
        </Button>
      ) : (
        <Notice icon={<Smartphone />}>
          <p>{t('invitation.useApp')}</p>
        </Notice>
      )}
    </div>
  );
}
