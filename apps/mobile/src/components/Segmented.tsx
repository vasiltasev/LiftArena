import { Pressable, Text, View } from 'react-native';

/** A row of mutually exclusive options (language, theme). Selected = filled + bold, not colour alone. */
export function Segmented<T extends string>({
  label,
  options,
  value,
  onChange,
}: {
  label: string;
  options: readonly { value: T; label: string }[];
  value: T;
  onChange: (value: T) => void;
}) {
  return (
    <View className="gap-2">
      <Text className="font-inter-medium text-sm text-muted-foreground">{label}</Text>
      <View accessibilityRole="radiogroup" accessibilityLabel={label} className="flex-row rounded-md border border-strong p-1">
        {options.map((option) => {
          const selected = option.value === value;
          return (
            <Pressable
              key={option.value}
              accessibilityRole="radio"
              accessibilityState={{ selected }}
              onPress={() => onChange(option.value)}
              className={`min-h-10 flex-1 items-center justify-center rounded-sm ${selected ? 'bg-muted' : ''}`}
            >
              <Text className={`text-sm ${selected ? 'font-inter-bold text-foreground' : 'font-inter text-muted-foreground'}`}>
                {option.label}
              </Text>
            </Pressable>
          );
        })}
      </View>
    </View>
  );
}
