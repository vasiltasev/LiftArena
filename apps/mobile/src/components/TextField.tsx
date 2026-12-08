import { Eye, EyeOff } from 'lucide-react-native';
import { useId, useState } from 'react';
import { Controller, type Control, type FieldValues, type Path } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, TextInput, View, type TextInputProps } from 'react-native';
import { errorKey } from '@liftarena/shared/i18n';
import { useTheme } from '@/theme/ThemeProvider';

/**
 * A labelled text input wired to React Hook Form. Error messages are error codes (shared Zod schemas or the API),
 * translated like every other error; the hint shows when there is no error. `password` adds a show / hide button
 * instead of a second "confirm password" field.
 */
export function TextField<T extends FieldValues>({
  control,
  name,
  label,
  hint,
  optional,
  password,
  ...input
}: {
  control: Control<T>;
  name: Path<T>;
  label: string;
  hint?: string;
  optional?: boolean;
  password?: boolean;
} & Omit<TextInputProps, 'value' | 'onChangeText' | 'onBlur' | 'secureTextEntry'>) {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const labelId = useId();
  const [visible, setVisible] = useState(false);

  return (
    <Controller
      control={control}
      name={name}
      render={({ field: { onChange, onBlur, value }, fieldState: { error } }) => (
        <View className="gap-1.5">
          <Text nativeID={labelId} className="font-inter-medium text-sm text-foreground">
            {label}
            {optional && <Text className="font-inter text-muted-foreground"> ({t('auth.optional')})</Text>}
          </Text>
          <View className="justify-center">
            <TextInput
              accessibilityLabel={label}
              accessibilityLabelledBy={labelId}
              accessibilityHint={error?.message ? t(errorKey(error.message)) : hint}
              value={(value as string | undefined) ?? ''}
              onChangeText={onChange}
              onBlur={onBlur}
              secureTextEntry={password && !visible}
              placeholderTextColor={palette['--color-text-muted']}
              className={`min-h-12 rounded-md border bg-surface px-3 font-inter text-base text-foreground ${password ? 'pr-12' : ''} ${error ? 'border-danger-text' : 'border-strong'}`}
              {...input}
            />
            {password && (
              <Pressable
                accessibilityRole="button"
                accessibilityLabel={visible ? t('auth.hidePassword') : t('auth.showPassword')}
                onPress={() => setVisible((v) => !v)}
                className="absolute right-0 h-12 w-12 items-center justify-center"
              >
                {visible ? <EyeOff size={20} color={palette['--color-text-secondary']} /> : <Eye size={20} color={palette['--color-text-secondary']} />}
              </Pressable>
            )}
          </View>
          {error?.message ? (
            <Text className="font-inter text-sm text-danger-text">{t(errorKey(error.message))}</Text>
          ) : (
            hint && <Text className="font-inter text-sm text-muted-foreground">{hint}</Text>
          )}
        </View>
      )}
    />
  );
}
