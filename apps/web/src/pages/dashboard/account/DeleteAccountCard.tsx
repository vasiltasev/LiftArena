import { zodResolver } from '@hookform/resolvers/zod';
import { useMutation } from '@tanstack/react-query';
import { TriangleAlert } from 'lucide-react';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { useNavigate } from 'react-router';
import { toast } from 'sonner';
import { z } from 'zod';
import { ApiError, deleteMe } from '@liftarena/shared/api';
import { requiredText } from '@liftarena/shared/validation';
import { useSignOut } from '@/auth/useAuth';
import { ErrorMessage } from '@/components/ErrorMessage';
import { describedBy, Field, PasswordInput } from '@/components/form';
import { Button } from '@/components/ui/button';
import { SectionCard } from './SectionCard';

const schema = z.object({ password: requiredText(128) });

/**
 * Delete account in two steps: the button opens a confirmation that explains what happens and asks for the password
 * (the API checks it, so an unlocked computer isn't enough). The confirm button names the action (DESIGN.md).
 * A gym's only owner is refused by the API with an explanation.
 */
export function DeleteAccountCard() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const signOut = useSignOut();
  const [open, setOpen] = useState(false);
  const {
    register,
    handleSubmit,
    setError,
    reset,
    formState: { errors },
  } = useForm<z.infer<typeof schema>>({ resolver: zodResolver(schema), defaultValues: { password: '' } });

  const remove = useMutation({
    mutationFn: (password: string) => deleteMe({ password }),
    meta: { handlesErrors: true },
    onSuccess: async () => {
      await signOut();
      toast.success(t('account.deleted'));
      void navigate('/', { replace: true });
    },
    onError: (error) => {
      if (error instanceof ApiError && error.code === 'identity.wrong_password') {
        setError('password', { type: 'server', message: error.code });
      }
    },
  });

  const showBanner = remove.isError && !(remove.error instanceof ApiError && remove.error.code === 'identity.wrong_password');

  return (
    <SectionCard title={t('account.dangerZone')}>
      {!open ? (
        <Button variant="destructive" onClick={() => setOpen(true)}>
          {t('account.deleteAccount')}
        </Button>
      ) : (
        <form onSubmit={handleSubmit(({ password }) => remove.mutate(password))} noValidate className="max-w-md space-y-4">
          <div className="flex items-start gap-3 rounded-lg bg-danger-subtle p-4 text-sm text-danger-text">
            <TriangleAlert aria-hidden className="mt-0.5 size-4 shrink-0" />
            <p>{t('account.deleteWarning')}</p>
          </div>
          {showBanner && <ErrorMessage error={remove.error} />}
          <Field id="deletePassword" label={t('account.deleteConfirmLabel')} error={errors.password}>
            <PasswordInput id="deletePassword" autoComplete="current-password" {...describedBy('deletePassword', errors.password)} {...register('password')} />
          </Field>
          <div className="flex flex-wrap gap-2">
            <Button type="submit" variant="destructive" disabled={remove.isPending}>
              {t('account.deleteAccount')}
            </Button>
            <Button
              type="button"
              variant="ghost"
              onClick={() => {
                reset();
                remove.reset();
                setOpen(false);
              }}
            >
              {t('common.cancel')}
            </Button>
          </div>
        </form>
      )}
    </SectionCard>
  );
}
