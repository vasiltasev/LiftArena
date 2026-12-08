import { Check } from 'lucide-react-native';
import { Pressable, Text, View } from 'react-native';
import { useTranslation } from 'react-i18next';
import { errorKey } from '@liftarena/shared/i18n';
import { useTheme } from '@/theme/ThemeProvider';

/**
 * A vertical list of options with a check mark (gender). Used instead of a segmented control when labels are long:
 * "Не сакам да кажам" doesn't fit a quarter of a phone's width. Selected = border + check + bold, not colour alone.
 */
export function OptionList<T extends string>({
  label,
  options,
  value,
  onChange,
  error,
}: {
  label: string;
  options: readonly { value: T; label: string }[];
  value: T | '' | undefined;
  onChange: (value: T) => void;
  error?: string;
}) {
  const { t } = useTranslation();
  const { palette } = useTheme();
  return (
    <View className="gap-1.5">
      <Text className="font-inter-medium text-sm text-foreground">{label}</Text>
      <View accessibilityRole="radiogroup" accessibilityLabel={label} className="gap-2">
        {options.map((option) => {
          const selected = option.value === value;
          return (
            <Pressable
              key={option.value}
              accessibilityRole="radio"
              accessibilityState={{ selected }}
              onPress={() => onChange(option.value)}
              className={`min-h-12 flex-row items-center justify-between rounded-md border px-3 ${selected ? 'border-foreground bg-muted' : error ? 'border-danger-text' : 'border-strong'}`}
            >
              <Text className={`text-base text-foreground ${selected ? 'font-inter-semibold' : 'font-inter'}`}>{option.label}</Text>
              {selected && <Check size={20} color={palette['--color-text-primary']} />}
            </Pressable>
          );
        })}
      </View>
      {error && <Text className="font-inter text-sm text-danger-text">{t(errorKey(error))}</Text>}
    </View>
  );
}
