import { useMutation, useQueryClient } from '@tanstack/react-query';
import { CircleCheck } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { ApiError, getGetMyWaiverQueryKey, signWaiver, useGetMe, useGetMyWaiver, useGetPublicGym } from '@liftarena/shared/api';
import { formatDate, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field, Notice } from '@/components/form';
import { Skeleton } from '@/components/Skeleton';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { AuthCard } from '@/pages/auth/AuthCard';

/**
 * Signing the gym's waiver on the web (#39), for members at a computer: read the text, type your name (the web
 * signature), and a guardian's name for people under 18. The app draws a signature instead.
 */
export default function SignWaiverPage() {
  const { t, i18n } = useTranslation();
  const { slug = '' } = useParams();
  const gym = useGetPublicGym(slug);
  const gymId = gym.data?.id ?? '';
  const me = useGetMe();
  const status = useGetMyWaiver(gymId, { query: { enabled: Boolean(gymId), retry: false } });
  const notAMember = status.error instanceof ApiError && status.error.status === 404;

  return (
    <AuthCard title={t('waiver.signTitle')} description={gym.data?.name ?? ''} wide>
      {(gym.isPending || (status.isPending && !notAMember && gymId)) && <Skeleton className="h-64 w-full" />}
      {gym.isError && <ErrorMessage error={gym.error} />}
      {notAMember && <p className="text-muted-foreground">{t('waiver.joinFirst')}</p>}
      {status.isError && !notAMember && <ErrorMessage error={status.error} />}
      {status.data && !status.data.active && <p className="text-muted-foreground">{t('waiver.nothingToSign')}</p>}
      {status.data?.active && !status.data.needsSignature && status.data.signed && (
        <Notice icon={<CircleCheck />} tone="success">
          <p>{t('waiver.signedOn', { version: status.data.signed.version, date: formatDate(status.data.signed.signedAt.slice(0, 10), i18n.language as Language) })}</p>
        </Notice>
      )}
      {status.data?.active && status.data.needsSignature && me.data && (
        <SignForm gymId={gymId} templateId={status.data.active.id} title={status.data.active.title} body={status.data.active.body} isMinor={status.data.isMinor} defaultName={`${me.data.firstName} ${me.data.lastName}`} />
      )}
      <p className="mt-6 text-center text-sm">
        <Link to={`/g/${slug}`} className="underline underline-offset-4">
          {t('waiver.backToGym')}
        </Link>
      </p>
    </AuthCard>
  );
}

function SignForm({ gymId, templateId, title, body, isMinor, defaultName }: { gymId: string; templateId: string; title: string; body: string; isMinor: boolean; defaultName: string }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [name, setName] = useState(defaultName);
  const [guardian, setGuardian] = useState('');
  const [agreed, setAgreed] = useState(false);
  const sign = useMutation({
    mutationFn: () => signWaiver(gymId, { templateId, signedName: name, guardianName: isMinor ? guardian : null }),
    meta: { handlesErrors: true },
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: getGetMyWaiverQueryKey(gymId) }),
  });
  const ready = agreed && name.trim() && (!isMinor || guardian.trim());

  return (
    <form
      className="space-y-5"
      onSubmit={(e) => {
        e.preventDefault();
        if (ready) sign.mutate();
      }}
    >
      <article className="max-h-96 space-y-2 overflow-y-auto rounded-lg border bg-muted/40 p-4 text-sm leading-relaxed" tabIndex={0} aria-label={title}>
        <h2 className="font-heading text-lg font-semibold">{title}</h2>
        <p className="whitespace-pre-wrap">{body}</p>
      </article>
      <Field id="signed-name" label={t('waiver.typedName')} hint={t('waiver.typedNameHint')}>
        <Input id="signed-name" value={name} onChange={(e) => setName(e.target.value)} aria-describedby="signed-name-hint" />
      </Field>
      {isMinor && (
        <Field id="guardian-name" label={t('waiver.guardianName')} hint={t('waiver.guardianHint')}>
          <Input id="guardian-name" value={guardian} onChange={(e) => setGuardian(e.target.value)} aria-describedby="guardian-name-hint" />
        </Field>
      )}
      <label className="flex items-start gap-2 text-sm">
        <input type="checkbox" className="mt-0.5 size-4 accent-primary" checked={agreed} onChange={(e) => setAgreed(e.target.checked)} />
        {t('waiver.agree')}
      </label>
      {sign.isError && <ErrorMessage error={sign.error} />}
      <Button type="submit" className="w-full" disabled={!ready || sign.isPending}>
        {t('waiver.sign')}
      </Button>
    </form>
  );
}
