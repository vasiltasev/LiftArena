import { CircleAlert, RotateCw } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { ApiError } from '@liftarena/shared/api';
import { errorKey } from '@liftarena/shared/i18n';
import { Button } from '@/components/ui/button';
import { cn } from 'cn';

/**
 * Shows any failed request in the user's language. The API returns ProblemDetails with a machine-readable `code`
 * (e.g. "tenancy.gym_not_found"); the text comes from translations, never from the server's English `detail`.
 * Unknown codes fall back to a generic message. The trace ID is shown small so a user can quote it to support and it
 * can be found in the logs. For a validation error the first field's reason is shown (e.g. "the start date is too far
 * ahead") instead of "check the highlighted fields", because a form doesn't always have an input for every field the
 * API checked.
 */
export function ErrorMessage({ error, onRetry, className }: { error: unknown; onRetry?: () => void; className?: string }) {
  const { t } = useTranslation();
  const apiError = error instanceof ApiError ? error : undefined;
  const code =
    apiError?.code === 'common.validation_failed'
      ? (Object.values(apiError.fieldErrors).flat()[0] ?? apiError.code)
      : apiError?.code;

  return (
    <div
      role="alert"
      className={cn('flex items-start gap-3 rounded-lg border border-danger-text/30 bg-danger-subtle p-4 text-danger-text', className)}
    >
      {/* Icon + text, never colour alone (DESIGN.md). */}
      <CircleAlert aria-hidden className="mt-0.5 size-5 shrink-0" />
      <div className="flex-1 space-y-2">
        <p className="font-medium">{t(errorKey(code))}</p>
        {apiError?.traceId && <p className="font-mono text-xs opacity-70">{apiError.traceId}</p>}
        {onRetry && (
          <Button variant="outline" size="sm" onClick={onRetry}>
            <RotateCw aria-hidden />
            {t('common.retry')}
          </Button>
        )}
      </div>
    </div>
  );
}
