import { Eye, EyeOff } from 'lucide-react';
import { useState, type ComponentProps, type ReactElement, type ReactNode } from 'react';
import type { FieldError, FieldValues, Path, UseFormSetError } from 'react-hook-form';
import { ApiError } from '@liftarena/shared/api';
import { fieldErrorCodes } from '@liftarena/shared/validation';
import { useTranslation } from 'react-i18next';
import { errorKey } from '@liftarena/shared/i18n';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { cn } from 'cn';

/**
 * Form building blocks every form uses: a label, the control, an optional hint and the error. Error messages are error
 * codes (from the shared Zod schemas or the API) translated like every other error.
 */
export function Field({
  id,
  label,
  hint,
  error,
  optional,
  children,
}: {
  id: string;
  label: string;
  hint?: string;
  error?: FieldError | undefined;
  optional?: boolean;
  children: ReactElement;
}) {
  const { t } = useTranslation();
  return (
    <div className="space-y-1.5">
      <Label htmlFor={id}>
        {label}
        {optional && <span className="font-normal text-muted-foreground"> ({t('auth.optional')})</span>}
      </Label>
      {children}
      {hint && !error && (
        <p id={`${id}-hint`} className="text-sm text-muted-foreground">
          {hint}
        </p>
      )}
      {error?.message && (
        <p id={`${id}-error`} className="text-sm text-danger-text">
          {t(errorKey(error.message))}
        </p>
      )}
    </div>
  );
}

/** Screen readers announce the field as invalid and read its error message (or the hint when valid). */
export function describedBy(id: string, error: unknown, hasHint = false) {
  if (error) {
    return { 'aria-invalid': true, 'aria-describedby': `${id}-error` } as const;
  }
  return hasHint ? ({ 'aria-describedby': `${id}-hint` } as const) : {};
}

/**
 * Password field with a show / hide button: lets people check what they typed instead of typing it twice (a
 * "confirm password" field adds effort without catching much).
 */
export function PasswordInput({ className, ...props }: ComponentProps<'input'>) {
  const { t } = useTranslation();
  const [visible, setVisible] = useState(false);
  return (
    <div className="relative">
      <Input {...props} type={visible ? 'text' : 'password'} className={cn('pr-10', className)} />
      <button
        type="button"
        onClick={() => setVisible((v) => !v)}
        aria-label={visible ? t('auth.hidePassword') : t('auth.showPassword')}
        aria-pressed={visible}
        className="absolute inset-y-0 right-0 flex w-10 items-center justify-center rounded-r-md text-muted-foreground outline-none hover:text-foreground focus-visible:ring-2 focus-visible:ring-ring"
      >
        {visible ? <EyeOff aria-hidden className="size-4" /> : <Eye aria-hidden className="size-4" />}
      </button>
    </div>
  );
}

/** Native select styled like Input: accessible and works with the keyboard and phone pickers out of the box. */
export function Select({ className, children, ...props }: ComponentProps<'select'> & { children: ReactNode }) {
  return (
    <select
      {...props}
      className={cn(
        'h-9 w-full rounded-md border border-input bg-transparent px-3 text-base shadow-xs outline-none focus-visible:border-ring focus-visible:ring-[3px] focus-visible:ring-ring/50 aria-invalid:border-destructive md:text-sm dark:bg-input/30',
        className,
      )}
    >
      {children}
    </select>
  );
}

/** A form-level message (success or info) with an icon, never colour alone. */
export function Notice({ icon, children, tone = 'info' }: { icon: ReactNode; children: ReactNode; tone?: 'info' | 'success' }) {
  return (
    <div
      role="status"
      className={cn(
        'flex items-start gap-3 rounded-lg p-4 text-sm',
        tone === 'success' ? 'bg-success-subtle text-success-text' : 'bg-info-subtle text-info-text',
      )}
    >
      <span className="mt-0.5 shrink-0 [&_svg]:size-4">{icon}</span>
      <div className="space-y-2">{children}</div>
    </div>
  );
}

/**
 * Puts the API's field errors (400 `errors: { field: [codes] }`) on the matching form fields. Returns false when the
 * error isn't about fields the form has, so the caller shows it as a form-level message instead.
 */
export function applyFieldErrors<T extends FieldValues>(error: unknown, setError: UseFormSetError<T>, fields: readonly Path<T>[]): boolean {
  if (!(error instanceof ApiError)) {
    return false;
  }
  let applied = false;
  for (const [field, code] of Object.entries(fieldErrorCodes(error.fieldErrors))) {
    if ((fields as readonly string[]).includes(field)) {
      setError(field as Path<T>, { type: 'server', message: code });
      applied = true;
    }
  }
  return applied;
}
