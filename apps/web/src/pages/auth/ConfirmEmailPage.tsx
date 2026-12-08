import { useMutation } from '@tanstack/react-query';
import { CheckCircle2 } from 'lucide-react';
import { useEffect, useRef } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useSearchParams } from 'react-router';
import { confirmEmail, type ConfirmEmailRequest } from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Notice } from '@/components/form';
import { Button } from '@/components/ui/button';
import { AuthCard } from './AuthCard';

/**
 * Opened from the confirmation email: /confirm-email?userId=...&token=... Confirms on load, exactly once per link:
 * React's development mode runs effects twice, and two simultaneous confirmations of the same user could collide on
 * the same database row (a repeat afterwards is fine: the API answers 204 for an already confirmed address).
 */
export default function ConfirmEmailPage() {
  const { t } = useTranslation();
  const [params] = useSearchParams();
  const userId = params.get('userId');
  const token = params.get('token');
  const confirm = useMutation({ mutationFn: (request: ConfirmEmailRequest) => confirmEmail(request), meta: { handlesErrors: true } });
  const { mutate } = confirm;
  const sentFor = useRef<string | null>(null);

  useEffect(() => {
    if (userId && token && sentFor.current !== token) {
      sentFor.current = token;
      mutate({ userId, token });
    }
  }, [userId, token, mutate]);

  if (!userId || !token) {
    return (
      <AuthCard title={t('auth.confirmFailedTitle')}>
        <p>{t('auth.linkMissing')}</p>
      </AuthCard>
    );
  }

  if (confirm.isError) {
    return (
      <AuthCard title={t('auth.confirmFailedTitle')}>
        <div className="space-y-4">
          <ErrorMessage error={confirm.error} />
          <Button variant="outline" asChild>
            <Link to="/check-inbox">{t('auth.resend')}</Link>
          </Button>
        </div>
      </AuthCard>
    );
  }

  if (confirm.isSuccess) {
    return (
      <AuthCard title={t('auth.confirmedTitle')}>
        <div className="space-y-4">
          <Notice tone="success" icon={<CheckCircle2 />}>
            <p>{t('auth.confirmedBody')}</p>
          </Notice>
          <Button asChild className="w-full">
            <Link to="/sign-in">{t('common.signIn')}</Link>
          </Button>
        </div>
      </AuthCard>
    );
  }

  return (
    <AuthCard title={t('auth.confirmingTitle')}>
      <div aria-busy className="h-2 w-full animate-pulse rounded bg-muted" />
    </AuthCard>
  );
}
