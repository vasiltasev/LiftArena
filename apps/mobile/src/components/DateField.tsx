import { useId, useState } from 'react';
import { Controller, type Control, type FieldValues, type Path } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Text, TextInput, View } from 'react-native';
import { errorKey } from '@liftarena/shared/i18n';
import { useTheme } from '@/theme/ThemeProvider';

/** "DD.MM.YYYY" as typed (the order people in North Macedonia write dates) ↔ the API's "YYYY-MM-DD". */
export function toIsoDate(typed: string): string {
  const digits = typed.replace(/\D/g, '');
  if (digits.length !== 8) return digits.length === 0 ? '' : typed; // incomplete: the schema reports it
  return `${digits.slice(4, 8)}-${digits.slice(2, 4)}-${digits.slice(0, 2)}`;
}

export function fromIsoDate(iso: string): string {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso);
  return match ? `${match[3]}.${match[2]}.${match[1]}` : iso;
}

/** Inserts the dots while typing: "2104" → "21.04". */
export function maskDate(text: string): string {
  const digits = text.replace(/\D/g, '').slice(0, 8);
  return [digits.slice(0, 2), digits.slice(2, 4), digits.slice(4, 8)].filter(Boolean).join('.');
}

/**
 * Date of birth as a number field with automatic dots, instead of a date picker: typing eight digits is faster than
 * scrolling a wheel back 30 years, and it needs no extra native module. The form stores the ISO date the API takes.
 */
export function DateField<T extends FieldValues>({ control, name, label }: { control: Control<T>; name: Path<T>; label: string }) {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const labelId = useId();

  return (
    <Controller
      control={control}
      name={name}
      render={({ field: { onChange, onBlur, value }, fieldState: { error } }) => (
        <DateInput
          labelId={labelId}
          label={label}
          initial={fromIsoDate(typeof value === 'string' ? value : '')}
          onChange={(typed) => onChange(toIsoDate(typed))}
          onBlur={onBlur}
          error={error?.message ? t(errorKey(error.message)) : undefined}
          placeholderColor={palette['--color-text-muted']}
        />
      )}
    />
  );
}

function DateInput({
  labelId,
  label,
  initial,
  onChange,
  onBlur,
  error,
  placeholderColor,
}: {
  labelId: string;
  label: string;
  initial: string;
  onChange: (typed: string) => void;
  onBlur: () => void;
  error: string | undefined;
  placeholderColor: string | undefined;
}) {
  const [text, setText] = useState(initial);
  return (
    <View className="gap-1.5">
      <Text nativeID={labelId} className="font-inter-medium text-sm text-foreground">
        {label}
      </Text>
      <TextInput
        accessibilityLabel={label}
        accessibilityLabelledBy={labelId}
        value={text}
        onChangeText={(next) => {
          const masked = maskDate(next);
          setText(masked);
          onChange(masked);
        }}
        onBlur={onBlur}
        keyboardType="number-pad"
        placeholder="DD.MM.YYYY"
        placeholderTextColor={placeholderColor}
        maxLength={10}
        className={`min-h-12 rounded-md border bg-surface px-3 font-inter text-base text-foreground ${error ? 'border-danger-text' : 'border-strong'}`}
      />
      {error && <Text className="font-inter text-sm text-danger-text">{error}</Text>}
    </View>
  );
}
