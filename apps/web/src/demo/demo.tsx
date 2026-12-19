import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Building2, Dumbbell, RefreshCw, ScanLine, User } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { useNavigate } from 'react-router';
import { demoLogin, useGetDemoInfo, useGetMe } from '@liftarena/shared/api';
import { signIn } from '@/auth/useAuth';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';

const icons: Record<string, typeof User> = { Owner: Building2, FrontDesk: ScanLine, Trainer: Dumbbell, Member: User };

/** Where each role starts: the dashboard for the gym's staff, the portal for members, the account page (pointing to the app) for trainers. */
const landing = (role: string) => (role === 'Owner' || role === 'FrontDesk' ? '/dashboard' : role === 'Member' ? '/me' : '/dashboard/account');

/**
 * "Log in as …" (#207): signs in as the demo person of that role (no password), forgets whatever the last role had
 * cached, and opens their start page. Also used by the banner's "Switch role".
 */
export function useDemoLogin() {
  const client = useQueryClient();
  const navigate = useNavigate();
  return useMutation({
    mutationFn: (role: string) => demoLogin({ role, deviceName: 'Demo' }),
    meta: { handlesErrors: true },
    onSuccess: (tokens, role) => {
      client.clear();
      localStorage.removeItem('liftarena.currentGym'); // the new role picks its own gym
      signIn(tokens);
      void navigate(landing(role), { replace: true });
    },
  });
}

/** One card per role for the landing page; nothing when the demo is off. */
export function DemoRoles() {
  const { t } = useTranslation();
  const info = useGetDemoInfo();
  const login = useDemoLogin();
  if (!info.data?.enabled) {
    return null;
  }

  return (
    <section aria-labelledby="demo-title" className="space-y-4">
      <div className="space-y-1">
        <p className="text-sm font-semibold uppercase tracking-wide text-primary">{t('demo.overline')}</p>
        <h2 id="demo-title" className="font-heading text-2xl font-bold">
          {t('demo.title')}
        </h2>
        <p className="text-muted-foreground">{t('demo.body')}</p>
      </div>
      <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
        {info.data.roles.map((role) => {
          const Icon = icons[role] ?? User;
          return (
            <Card key={role}>
              <CardContent className="flex h-full flex-col gap-2 pt-6">
                <Icon aria-hidden className="size-7 text-primary" />
                <p className="font-semibold">{t(`demo.roles.${role}`)}</p>
                <p className="flex-1 text-sm text-muted-foreground">{t(`demo.what.${role}`)}</p>
                <Button disabled={login.isPending} onClick={() => login.mutate(role)}>
                  {t('demo.logInAs', { role: t(`demo.roles.${role}`).toLowerCase() })}
                </Button>
              </CardContent>
            </Card>
          );
        })}
      </div>
      {login.isError && <ErrorMessage error={login.error} />}
      <p className="text-sm text-muted-foreground">{t('demo.mobileNote')}</p>
    </section>
  );
}

/** Shown on every dashboard page while signed in as a demo person: it's sample data, and another role is one click away. */
export function DemoBanner() {
  const { t } = useTranslation();
  const me = useGetMe();
  const info = useGetDemoInfo({ query: { enabled: Boolean(me.data?.isDemo) } });
  const login = useDemoLogin();
  if (!me.data?.isDemo) {
    return null;
  }

  return (
    <div role="status" className="mb-4 flex flex-wrap items-center gap-3 rounded-lg bg-info-subtle px-4 py-2 text-sm text-info-text">
      <Badge variant="info">{t('demo.badge')}</Badge>
      <span className="flex-1">{t('demo.bannerBody')}</span>
      <label className="flex items-center gap-2 font-medium">
        <RefreshCw aria-hidden className="size-4" />
        {t('demo.switchRole')}
        <select
          className="rounded-md border border-input bg-background px-2 py-1 text-foreground"
          value=""
          disabled={login.isPending}
          onChange={(e) => e.target.value && login.mutate(e.target.value)}
        >
          <option value="">{t('demo.choose')}</option>
          {(info.data?.roles ?? []).map((role) => (
            <option key={role} value={role}>
              {t(`demo.roles.${role}`)}
            </option>
          ))}
        </select>
      </label>
    </div>
  );
}
