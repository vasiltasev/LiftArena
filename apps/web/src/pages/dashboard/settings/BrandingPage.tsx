import { useMutation, useQueryClient } from '@tanstack/react-query';
import { CircleCheck, ImageOff, TriangleAlert, Upload } from 'lucide-react';
import { useEffect, useRef, useState, type CSSProperties } from 'react';
import { useTranslation } from 'react-i18next';
import { toast } from 'sonner';
import {
  ApiError,
  deleteBrandingHero,
  deleteBrandingLogo,
  getGetBrandingQueryKey,
  updateBranding,
  useGetBranding,
  type BrandingResponse,
} from '@liftarena/shared/api';
import { errorKey } from '@liftarena/shared/i18n';
import { checkBranding, headingFonts, toCssVariables, type ColorMode, type GymBrandingInput } from '@liftarena/shared/theme';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field, Select } from '@/components/form';
import { Skeleton } from '@/components/Skeleton';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { uploadBrandingImage, type BrandingImage } from '@/gym/brandingImages';
import { useGymAccess } from '@/gym/useGymAccess';
import { ensureHeadingFont } from '@/theme/headingFont';

type Draft = Required<Pick<GymBrandingInput, 'primaryColor' | 'secondaryColor' | 'accentColor'>> & { fontFamily: string };
const hex = /^#[0-9A-Fa-f]{6}$/;

/**
 * Settings → Branding (#23, DESIGN.md "Brand slots"). The gym picks three colors and a heading font; the preview shows
 * them in light and dark mode with the computed text colors. Low contrast only warns (saving stays allowed, as
 * DESIGN.md decides). Saving sends the version the page loaded as If-Match: if someone saved in between, the API
 * answers 412 and the page reloads their version instead of overwriting it.
 * Logo and hero image are saved on their own (upload → the API checks and publishes, #23); that changes the version
 * too, so the form always sends the latest version, and only resets when the saved colors themselves changed.
 */
export default function BrandingPage() {
  const { t } = useTranslation();
  const access = useGymAccess();
  const gymId = access.gym?.gymId ?? '';
  const branding = useGetBranding(gymId, { query: { enabled: Boolean(gymId) } });

  return (
    <div className="mx-auto max-w-4xl space-y-6">
      <div className="space-y-1">
        <h1 className="font-heading text-2xl font-bold">{t('settings.branding')}</h1>
        <p className="text-muted-foreground">{t('settings.brandingHint')}</p>
      </div>
      {!access.isPending && !access.gym && <p className="text-muted-foreground">{t('settings.noGym')}</p>}
      {branding.isError && <ErrorMessage error={branding.error} onRetry={() => void branding.refetch()} />}
      {branding.isPending && access.gym && <Skeleton className="h-80 w-full" />}
      {branding.data && (
        <>
          <BrandingForm key={colorsKey(branding.data)} gymId={gymId} saved={branding.data} canEdit={access.can('Branding.Edit')} />
          <ImagesCard gymId={gymId} saved={branding.data} canEdit={access.can('Branding.Edit')} />
        </>
      )}
    </div>
  );
}

/** The form resets only when the saved look changed (someone else saved), not when an image upload bumped the version. */
const colorsKey = (b: BrandingResponse) => [b.primaryColor, b.secondaryColor, b.accentColor, b.fontFamily].join('|');

function BrandingForm({ gymId, saved, canEdit }: { gymId: string; saved: BrandingResponse; canEdit: boolean }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [draft, setDraft] = useState<Draft>({
    primaryColor: saved.primaryColor,
    secondaryColor: saved.secondaryColor,
    accentColor: saved.accentColor,
    fontFamily: saved.fontFamily,
  });
  const valid = hex.test(draft.primaryColor) && hex.test(draft.secondaryColor) && hex.test(draft.accentColor);
  const contrast = valid ? checkBranding(draft) : null;
  const dirty = (Object.keys(draft) as (keyof Draft)[]).some((key) => draft[key].toUpperCase() !== saved[key].toUpperCase());

  useEffect(() => ensureHeadingFont(draft.fontFamily), [draft.fontFamily]);

  const save = useMutation({
    mutationFn: () => updateBranding(gymId, draft, { headers: { 'If-Match': `"${saved.version}"` } }),
    meta: { handlesErrors: true },
    onSuccess: (updated) => {
      queryClient.setQueryData(getGetBrandingQueryKey(gymId), updated);
      toast.success(t('settings.saved'));
    },
    onError: (error) => {
      if (error instanceof ApiError && error.status === 412) {
        void queryClient.invalidateQueries({ queryKey: getGetBrandingQueryKey(gymId) }); // show what the other person saved
      }
    },
  });

  const color = (key: 'primaryColor' | 'secondaryColor' | 'accentColor', label: string, hint: string) => (
    <Field id={key} label={label} hint={hint} error={hex.test(draft[key]) ? undefined : { type: 'pattern', message: 'tenancy.color_invalid' }}>
      <div className="flex items-center gap-2">
        <input
          type="color"
          aria-label={`${label} (picker)`}
          value={hex.test(draft[key]) ? draft[key] : '#000000'}
          disabled={!canEdit}
          onChange={(event) => setDraft({ ...draft, [key]: event.target.value.toUpperCase() })}
          className="h-9 w-12 cursor-pointer rounded-md border bg-transparent p-1"
        />
        <Input id={key} value={draft[key]} disabled={!canEdit} maxLength={7} onChange={(event) => setDraft({ ...draft, [key]: event.target.value })} className="w-32 font-mono" />
      </div>
    </Field>
  );

  return (
    <div className="grid gap-6 lg:grid-cols-2">
      <Card>
        <CardContent className="space-y-4 pt-6">
          {color('primaryColor', t('settings.primary'), t('settings.primaryHint'))}
          {color('secondaryColor', t('settings.secondary'), t('settings.secondaryHint'))}
          {color('accentColor', t('settings.accent'), t('settings.accentHint'))}
          <Field id="fontFamily" label={t('settings.font')} hint={t('settings.fontHint')}>
            <Select id="fontFamily" value={draft.fontFamily} disabled={!canEdit} onChange={(event) => setDraft({ ...draft, fontFamily: event.target.value })}>
              {headingFonts.map((font) => (
                <option key={font} value={font}>
                  {font}
                </option>
              ))}
            </Select>
          </Field>
          {contrast && (
            <div
              role="status"
              className={`flex items-start gap-2 rounded-lg p-3 text-sm ${contrast.readable ? 'bg-success-subtle text-success-text' : 'bg-warning-subtle text-warning-text'}`}
            >
              {contrast.readable ? <CircleCheck aria-hidden className="mt-0.5 size-4 shrink-0" /> : <TriangleAlert aria-hidden className="mt-0.5 size-4 shrink-0" />}
              <p>{t(contrast.readable ? 'settings.contrastOk' : 'settings.contrastWarning', { ratio: contrast.onPrimaryContrast })}</p>
            </div>
          )}
          {save.isError && !(save.error instanceof ApiError && save.error.status === 412) && <ErrorMessage error={save.error} />}
          {save.isError && save.error instanceof ApiError && save.error.status === 412 && (
            <p role="alert" className="text-sm text-danger-text">
              {t(errorKey(save.error.code))}
            </p>
          )}
          {canEdit ? (
            <Button disabled={!valid || !dirty || save.isPending} onClick={() => save.mutate()}>
              {t('common.save')}
            </Button>
          ) : (
            <p className="text-sm text-muted-foreground">{t('settings.notAllowed')}</p>
          )}
        </CardContent>
      </Card>
      <div className="space-y-4">
        <h2 className="font-semibold">{t('settings.preview')}</h2>
        {valid && (['light', 'dark'] as const).map((mode) => <Preview key={mode} mode={mode} draft={draft} />)}
      </div>
    </div>
  );
}

/** The draft brand applied to a few real components through the same CSS variables the app uses. */
function Preview({ mode, draft }: { mode: ColorMode; draft: Draft }) {
  const { t } = useTranslation();
  const variables = toCssVariables(mode, draft) as CSSProperties;
  return (
    <Card style={variables} className="bg-canvas text-foreground" data-testid={`preview-${mode}`}>
      <CardHeader>
        <CardTitle className="text-xs font-medium uppercase text-muted-foreground">{t(mode === 'light' ? 'settings.previewLight' : 'settings.previewDark')}</CardTitle>
      </CardHeader>
      <CardContent className="space-y-3">
        <div className="flex items-center justify-between gap-3 rounded-lg border bg-surface p-3">
          <div>
            <p className="font-heading text-lg font-bold">{t('settings.sampleTitle')}</p>
            <div className="mt-1 flex gap-1">
              <span className="rounded-full bg-brand-secondary px-2 py-0.5 text-xs font-medium text-on-brand-secondary">{t('settings.sampleChip')}</span>
              <span className="rounded-full bg-brand-accent px-2 py-0.5 text-xs font-medium text-on-brand-accent">{t('settings.sampleNew')}</span>
            </div>
          </div>
          <span className="rounded-md bg-primary px-4 py-2 text-sm font-semibold text-primary-foreground">{t('settings.sampleButton')}</span>
        </div>
      </CardContent>
    </Card>
  );
}

const imageTypes = 'image/png,image/jpeg,image/webp';

/** Logo and hero image: upload, replace, remove. Each change is saved at once (no Save button). */
function ImagesCard({ gymId, saved, canEdit }: { gymId: string; saved: BrandingResponse; canEdit: boolean }) {
  const { t } = useTranslation();
  return (
    <Card>
      <CardHeader className="space-y-1">
        <CardTitle>
          <h2 className="text-lg font-semibold">{t('settings.images')}</h2>
        </CardTitle>
        <p className="text-sm text-muted-foreground">{t('settings.imagesHint')}</p>
      </CardHeader>
      <CardContent className="grid gap-6 sm:grid-cols-2">
        <ImageSlot gymId={gymId} image="logo" url={saved.logoUrl ?? null} canEdit={canEdit} />
        <ImageSlot gymId={gymId} image="hero" url={saved.heroImageUrl ?? null} canEdit={canEdit} />
      </CardContent>
    </Card>
  );
}

function ImageSlot({ gymId, image, url, canEdit }: { gymId: string; image: BrandingImage; url: string | null; canEdit: boolean }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const input = useRef<HTMLInputElement>(null);
  const label = t(image === 'logo' ? 'settings.logo' : 'settings.hero');

  const onSaved = (updated: BrandingResponse) => {
    queryClient.setQueryData(getGetBrandingQueryKey(gymId), updated);
    toast.success(t('settings.saved'));
  };
  const upload = useMutation({ mutationFn: (file: Blob) => uploadBrandingImage(gymId, image, file), meta: { handlesErrors: true }, onSuccess: onSaved });
  const remove = useMutation({
    mutationFn: () => (image === 'logo' ? deleteBrandingLogo(gymId) : deleteBrandingHero(gymId)),
    meta: { handlesErrors: true },
    onSuccess: onSaved,
  });
  const busy = upload.isPending || remove.isPending;

  return (
    <div className="space-y-3">
      <div>
        <p className="font-medium">{label}</p>
        <p className="text-sm text-muted-foreground">{t(image === 'logo' ? 'settings.logoHint' : 'settings.heroHint')}</p>
      </div>
      <div className={`flex items-center justify-center overflow-hidden rounded-lg border bg-muted ${image === 'logo' ? 'h-24' : 'aspect-[16/7]'}`}>
        {url ? (
          <img src={url} alt={label} className={image === 'logo' ? 'max-h-16 max-w-[80%] object-contain' : 'size-full object-cover'} />
        ) : (
          <span className="flex items-center gap-2 text-sm text-muted-foreground">
            <ImageOff aria-hidden className="size-4" />
            {t('settings.noImage')}
          </span>
        )}
      </div>
      {(upload.isError || remove.isError) && <ErrorMessage error={upload.error ?? remove.error} />}
      {canEdit && (
        <div className="flex flex-wrap gap-2">
          <input
            ref={input}
            type="file"
            accept={imageTypes}
            className="sr-only"
            aria-label={`${label}: ${t('settings.uploadImage')}`}
            onChange={(event) => {
              const file = event.target.files?.[0];
              event.target.value = ''; // choosing the same file again still triggers a change
              if (file) {
                upload.mutate(file);
              }
            }}
          />
          <Button variant="outline" size="sm" disabled={busy} onClick={() => input.current?.click()}>
            <Upload aria-hidden />
            {url ? t('settings.replaceImage') : t('settings.uploadImage')}
          </Button>
          {url && (
            <Button variant="ghost" size="sm" disabled={busy} onClick={() => remove.mutate()}>
              {t('settings.removeImage')}
              <span className="sr-only">: {label}</span>
            </Button>
          )}
        </div>
      )}
    </div>
  );
}
