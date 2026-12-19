import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useGetMyExerciseProgress, useGetMyExercises, useGetMyWorkouts } from '@liftarena/shared/api';
import { formatDate, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field, Select } from '@/components/form';
import { Badge } from '@/components/ui/badge';
import { Section } from './common';

/**
 * Workouts on the web (#208): the history and the records per exercise, read-only. Logging stays in the app, where it
 * happens between sets on the gym floor (decided for Phase 4); workouts belong to the person, so all gyms show.
 */
export default function PortalWorkouts() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const history = useGetMyWorkouts({ limit: 30 });
  const exercises = useGetMyExercises();
  const [exerciseId, setExerciseId] = useState('');
  const chosen = exerciseId || exercises.data?.[0]?.id || '';
  const progress = useGetMyExerciseProgress(chosen, { query: { enabled: Boolean(chosen) } });
  const kg = (value: number | null | undefined) => (value == null ? '—' : `${new Intl.NumberFormat(language === 'mk' ? 'mk-MK' : 'en-GB').format(value)} kg`);

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h1 className="font-heading text-2xl font-bold">{t('portal.nav.workouts')}</h1>
        <Badge variant="neutral">{t('portal.logInApp')}</Badge>
      </div>
      <div className="grid gap-4 md:grid-cols-2">
        <Section title={t('mobile.workouts.history')}>
          {history.isError && <ErrorMessage error={history.error} onRetry={() => void history.refetch()} />}
          {history.isSuccess && history.data.items.length === 0 && <p className="text-muted-foreground">{t('portal.noWorkouts')}</p>}
          {(history.data?.items ?? []).map((w) => (
            <div key={w.id} className="border-t pt-2 text-sm first:border-t-0 first:pt-0">
              <p className="font-medium">{formatDate(w.date, language)}</p>
              <p className="text-muted-foreground">
                {[w.exerciseNames.join(', '), t('mobile.workouts.sets', { count: w.setCount }), t(`mobile.workouts.modes.${w.trainingMode}`)].filter(Boolean).join(' · ')}
              </p>
            </div>
          ))}
        </Section>
        <Section title={t('mobile.workouts.progress')}>
          {(exercises.data?.length ?? 0) === 0 ? (
            <p className="text-muted-foreground">{t('portal.noExercises')}</p>
          ) : (
            <>
              <Field id="portal-exercise" label={t('portal.exercise')}>
                <Select id="portal-exercise" value={chosen} onChange={(e) => setExerciseId(e.target.value)}>
                  {(exercises.data ?? []).map((e) => (
                    <option key={e.id} value={e.id}>
                      {e.name}
                    </option>
                  ))}
                </Select>
              </Field>
              {progress.data && (
                <dl className="grid grid-cols-2 gap-3">
                  <div>
                    <dt className="text-sm text-muted-foreground">{t('portal.heaviest')}</dt>
                    <dd className="text-2xl font-bold">{kg(progress.data.heaviestKg)}</dd>
                  </div>
                  <div>
                    <dt className="text-sm text-muted-foreground">{t('portal.oneRepMax')}</dt>
                    <dd className="text-2xl font-bold">{kg(progress.data.estimatedOneRepMaxKg)}</dd>
                  </div>
                </dl>
              )}
            </>
          )}
        </Section>
      </div>
    </div>
  );
}
