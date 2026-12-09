import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Scale } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { toast } from 'sonner';
import {
  getGetWaiverDraftQueryKey,
  getGetWaiverQueryKey,
  publishWaiver,
  saveWaiverDraft,
  useGetWaiverDraft,
  type DraftResponse,
} from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field, Notice } from '@/components/form';
import { Skeleton } from '@/components/Skeleton';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { useGymAccess } from '@/gym/useGymAccess';

/**
 * The gym's waiver (#39), in Settings and in the setup wizard: edit the draft (a starter text until the first save),
 * then publish it as the next version. Published versions never change. "Sign again" decides whether people who signed
 * an older version must sign this one before their next entry.
 */
export function WaiverEditor({ onPublished }: { onPublished?: () => void }) {
  const { t } = useTranslation();
  const access = useGymAccess();
  const gymId = access.gym?.gymId ?? '';
  const draft = useGetWaiverDraft(gymId, { query: { enabled: Boolean(gymId) && access.can('Waiver.Manage') } });

  if (access.gym && !access.isPending && !access.can('Waiver.Manage')) {
    return <p className="text-muted-foreground">{t('settings.notAllowed')}</p>;
  }
  if (draft.isError) {
    return <ErrorMessage error={draft.error} onRetry={() => void draft.refetch()} />;
  }
  if (!draft.data) {
    return <Skeleton className="h-96 w-full" />;
  }
  return <Editor key={`${draft.data.saved}-${draft.data.activeVersion}`} gymId={gymId} draft={draft.data} onPublished={onPublished} />;
}

function Editor({ gymId, draft, onPublished }: { gymId: string; draft: DraftResponse; onPublished?: () => void }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [title, setTitle] = useState(draft.title);
  const [body, setBody] = useState(draft.body);
  const [requiresResign, setRequiresResign] = useState(draft.requiresResign);
  const [tried, setTried] = useState(false);
  const dirty = title !== draft.title || body !== draft.body || requiresResign !== draft.requiresResign || !draft.saved;
  const invalid = !title.trim() || !body.trim();
  const refresh = () => {
    void queryClient.invalidateQueries({ queryKey: getGetWaiverDraftQueryKey(gymId) });
    void queryClient.invalidateQueries({ queryKey: getGetWaiverQueryKey(gymId) });
  };

  const save = useMutation({ mutationFn: () => saveWaiverDraft(gymId, { title, body, requiresResign }), meta: { handlesErrors: true } });
  const publish = useMutation({
    mutationFn: async () => {
      if (dirty) await save.mutateAsync();
      return publishWaiver(gymId);
    },
    meta: { handlesErrors: true },
    onSuccess: (published) => {
      refresh();
      toast.success(t('waiver.published', { version: published.version }));
      onPublished?.();
    },
  });

  return (
    <div className="space-y-5">
      <Notice icon={<Scale />}>
        <p>{t('waiver.notLegalAdvice')}</p>
      </Notice>
      {draft.activeVersion ? (
        <p className="text-sm text-muted-foreground">{t('waiver.activeVersion', { version: draft.activeVersion })}</p>
      ) : (
        <p className="text-sm text-muted-foreground">{t('waiver.noneYet')}</p>
      )}
      <Field id="waiver-title" label={t('waiver.title')} error={tried && !title.trim() ? { type: 'required', message: 'common.required' } : undefined}>
        <Input id="waiver-title" value={title} maxLength={200} onChange={(e) => setTitle(e.target.value)} />
      </Field>
      <Field id="waiver-body" label={t('waiver.text')} error={tried && !body.trim() ? { type: 'required', message: 'common.required' } : undefined}>
        <textarea
          id="waiver-body"
          value={body}
          rows={16}
          maxLength={20000}
          onChange={(e) => setBody(e.target.value)}
          className="w-full rounded-md border border-input bg-transparent p-3 text-sm leading-relaxed outline-none focus-visible:border-ring focus-visible:ring-[3px] focus-visible:ring-ring/50"
        />
      </Field>
      {draft.activeVersion && (
        <label className="flex items-start gap-2 text-sm">
          <input type="checkbox" className="mt-0.5 size-4 accent-primary" checked={requiresResign} onChange={(e) => setRequiresResign(e.target.checked)} />
          <span>
            <span className="font-medium">{t('waiver.requiresResign')}</span>
            <span className="block text-muted-foreground">{t('waiver.requiresResignHint')}</span>
          </span>
        </label>
      )}
      {(save.isError || publish.isError) && <ErrorMessage error={save.error ?? publish.error} />}
      <div className="flex flex-wrap gap-2">
        <Button
          disabled={publish.isPending}
          onClick={() => {
            setTried(true);
            if (!invalid) publish.mutate();
          }}
        >
          {t('waiver.publish', { version: (draft.activeVersion ?? 0) + 1 })}
        </Button>
        <Button
          variant="outline"
          disabled={!dirty || save.isPending}
          onClick={() => {
            setTried(true);
            if (!invalid) save.mutate(undefined, { onSuccess: () => { refresh(); toast.success(t('waiver.draftSaved')); } });
          }}
        >
          {t('waiver.saveDraft')}
        </Button>
      </div>
    </div>
  );
}
