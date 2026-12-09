import { zodResolver } from '@hookform/resolvers/zod';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { CircleCheck, Info, LoaderCircle, TriangleAlert } from 'lucide-react';
import { useEffect, useMemo, useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { toast } from 'sonner';
import { createGym, getGetMyGymsQueryKey, useCheckGymSlug } from '@liftarena/shared/api';
import { createGymSchema, slugFromName, slugSchema, type CreateGymValues } from '@liftarena/shared/validation';
import { ErrorMessage } from '@/components/ErrorMessage';
import { applyFieldErrors, describedBy, Field, Select } from '@/components/form';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { setCurrentGym } from '@/gym/currentGym';
import { i18n } from '@/lib/i18n';
import { timeZones } from '@/lib/timeZones';
import { setupPath } from './steps';

const fields = ['name', 'slug', 'defaultTimeZone', 'defaultLanguage'] as const;

/** The value after the person stopped typing for `delay` ms, so the address isn't checked on every keystroke. */
function useDebounced<T>(value: T, delay: number): T {
  const [debounced, setDebounced] = useState(value);
  useEffect(() => {
    const timer = setTimeout(() => setDebounced(value), delay);
    return () => clearTimeout(timer);
  }, [value, delay]);
  return debounced;
}

/**
 * Wizard step 1 for a new gym (#22, flow 1). The address is suggested from the name (Cyrillic transliterated) until
 * the owner edits it themselves, and checked against the API while they type. Creating the gym starts the trial, makes
 * this person its Owner and selects it in the dashboard, then the wizard continues with branding.
 */
export default function CreateGymPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const zones = useMemo(() => timeZones(), []);
  const [slugEdited, setSlugEdited] = useState(false);
  const {
    register,
    handleSubmit,
    setValue,
    setError,
    control,
    formState: { errors },
  } = useForm<CreateGymValues>({
    resolver: zodResolver(createGymSchema),
    defaultValues: { name: '', slug: '', defaultTimeZone: 'Europe/Skopje', defaultLanguage: i18n.language === 'en' ? 'en' : 'mk' },
  });

  const name = useWatch({ control, name: 'name' });
  const slug = useWatch({ control, name: 'slug' });
  useEffect(() => {
    if (!slugEdited) {
      setValue('slug', slugFromName(name));
    }
  }, [name, slugEdited, setValue]);

  const debouncedSlug = useDebounced(slug.trim(), 400);
  const wellFormed = slugSchema.safeParse(debouncedSlug).success;
  const availability = useCheckGymSlug({ slug: debouncedSlug }, { query: { enabled: wellFormed, staleTime: 10_000 } });

  const create = useMutation({
    mutationFn: (values: CreateGymValues) => createGym(values),
    meta: { handlesErrors: true },
    onSuccess: async (gym) => {
      setCurrentGym(gym.id);
      await queryClient.invalidateQueries({ queryKey: getGetMyGymsQueryKey() });
      toast.success(t('setup.created'));
      void navigate(setupPath(gym.id, 'branding'), { replace: true });
    },
    onError: (error) => {
      applyFieldErrors(error, setError, fields);
    },
  });

  const onSubmit = handleSubmit((values) => create.mutate(values));
  const slugStatus = slug.trim() !== debouncedSlug || !wellFormed ? null : availability;

  return (
    <div className="mx-auto max-w-xl space-y-6">
      <Card>
        <CardHeader className="space-y-1">
          <CardTitle>
            <h1 className="font-heading text-2xl font-bold">{t('setup.createTitle')}</h1>
          </CardTitle>
          <p className="text-muted-foreground">{t('setup.createSubtitle')}</p>
        </CardHeader>
        <CardContent>
          <form onSubmit={onSubmit} noValidate className="space-y-4">
            <Field id="gym-name" label={t('setup.name')} error={errors.name}>
              <Input id="gym-name" autoFocus {...describedBy('gym-name', errors.name)} {...register('name')} />
            </Field>
            <Field id="gym-slug" label={t('setup.slug')} hint={t('setup.slugHint')} error={errors.slug}>
              <div className="space-y-1.5">
                <div className="flex items-center rounded-md border border-input focus-within:border-ring focus-within:ring-[3px] focus-within:ring-ring/50">
                  <span className="select-none pl-3 text-sm text-muted-foreground">/g/</span>
                  <input
                    id="gym-slug"
                    spellCheck={false}
                    autoCapitalize="none"
                    className="h-9 w-full min-w-0 bg-transparent px-1 text-base outline-none md:text-sm"
                    {...describedBy('gym-slug', errors.slug, true)}
                    {...register('slug', { onChange: () => setSlugEdited(true) })}
                  />
                </div>
                {slugStatus?.isFetching && (
                  <p className="flex items-center gap-1.5 text-sm text-muted-foreground" role="status">
                    <LoaderCircle aria-hidden className="size-4 animate-spin" />
                    {t('setup.slugChecking')}
                  </p>
                )}
                {!slugStatus?.isFetching && slugStatus?.data && (
                  <p role="status" className={`flex items-center gap-1.5 text-sm ${slugStatus.data.available ? 'text-success-text' : 'text-danger-text'}`}>
                    {slugStatus.data.available ? <CircleCheck aria-hidden className="size-4" /> : <TriangleAlert aria-hidden className="size-4" />}
                    {slugStatus.data.available ? t('setup.slugAvailable') : t(`errors.tenancy.slug_${slugStatus.data.reason ?? 'invalid'}`)}
                  </p>
                )}
              </div>
            </Field>
            <div className="grid gap-4 sm:grid-cols-2">
              <Field id="gym-zone" label={t('setup.timeZone')} error={errors.defaultTimeZone}>
                <Select id="gym-zone" {...register('defaultTimeZone')}>
                  {zones.map((zone) => (
                    <option key={zone} value={zone}>
                      {zone}
                    </option>
                  ))}
                </Select>
              </Field>
              <Field id="gym-language" label={t('setup.language')} hint={t('setup.languageHint')} error={errors.defaultLanguage}>
                <Select id="gym-language" {...describedBy('gym-language', errors.defaultLanguage, true)} {...register('defaultLanguage')}>
                  <option value="mk">{t('language.mk')}</option>
                  <option value="en">{t('language.en')}</option>
                </Select>
              </Field>
            </div>
            {create.isError && !(errors.name || errors.slug || errors.defaultTimeZone || errors.defaultLanguage) && <ErrorMessage error={create.error} />}
            <Button type="submit" className="w-full" disabled={create.isPending || slugStatus?.data?.available === false}>
              {t('setup.create')}
            </Button>
          </form>
        </CardContent>
      </Card>
      <p className="flex items-start gap-2 text-sm text-muted-foreground">
        <Info aria-hidden className="mt-0.5 size-4 shrink-0" />
        <span>
          {t('setup.memberHint')} <Link to="/dashboard/account" className="underline underline-offset-2">{t('nav.account')}</Link>
        </span>
      </p>
    </div>
  );
}
