import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Camera, Trash2, UserRound } from 'lucide-react';
import { useRef } from 'react';
import { useTranslation } from 'react-i18next';
import { toast } from 'sonner';
import { deleteMyPhoto, getGetMeQueryKey, type MeResponse } from '@liftarena/shared/api';
import { acceptedTypes, uploadPhoto } from '@/account/photo';
import { Button } from '@/components/ui/button';
import { SectionCard } from './SectionCard';

/** Profile photo: shown to the front desk on every check-in, so a lent phone doesn't get someone else in. */
export function PhotoCard({ me }: { me: MeResponse }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const input = useRef<HTMLInputElement>(null);
  const saveMe = (updated: MeResponse) => queryClient.setQueryData(getGetMeQueryKey(), updated);

  const upload = useMutation({
    mutationFn: (file: Blob) => uploadPhoto(file),
    onSuccess: (updated) => {
      saveMe(updated);
      toast.success(t('account.photoUpdated'));
    },
  });

  const remove = useMutation({
    mutationFn: () => deleteMyPhoto(),
    onSuccess: () => {
      saveMe({ ...me, photoUrl: null });
      toast.success(t('account.photoRemoved'));
    },
  });

  const onFile = (file: File | undefined) => {
    if (!file) return;
    if (!acceptedTypes.includes(file.type)) {
      toast.error(t('account.photoTooLarge'));
      return;
    }
    upload.mutate(file);
  };

  return (
    <SectionCard title={t('account.photo')} description={t('account.photoHint')}>
      <div className="flex flex-wrap items-center gap-4">
        <div className="flex size-20 shrink-0 items-center justify-center overflow-hidden rounded-full bg-muted">
          {me.photoUrl ? (
            <img src={me.photoUrl} alt={`${me.firstName} ${me.lastName}`} className="size-full object-cover" />
          ) : (
            <UserRound aria-hidden className="size-10 text-muted-foreground" />
          )}
        </div>
        <div className="flex flex-wrap gap-2">
          <input
            ref={input}
            type="file"
            accept={acceptedTypes.join(',')}
            className="sr-only"
            tabIndex={-1}
            aria-hidden
            data-testid="photo-input"
            onChange={(event) => {
              onFile(event.target.files?.[0]);
              event.target.value = ''; // choosing the same file again still triggers a change
            }}
          />
          <Button variant="outline" disabled={upload.isPending} onClick={() => input.current?.click()}>
            <Camera aria-hidden />
            {upload.isPending ? t('account.uploading') : me.photoUrl ? t('account.changePhoto') : t('account.addPhoto')}
          </Button>
          {me.photoUrl && (
            <Button variant="ghost" disabled={remove.isPending || upload.isPending} onClick={() => remove.mutate()}>
              <Trash2 aria-hidden />
              {t('account.removePhoto')}
            </Button>
          )}
        </div>
      </div>
    </SectionCard>
  );
}
