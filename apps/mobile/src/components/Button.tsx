import type { ReactNode } from 'react';
import { ActivityIndicator, Pressable, Text } from 'react-native';
import { useTheme } from '@/theme/ThemeProvider';

type Variant = 'primary' | 'outline' | 'destructive';

const containers: Record<Variant, string> = {
  primary: 'bg-primary active:bg-primary-hover',
  outline: 'border border-strong active:bg-muted',
  // DESIGN.md: destructive is outlined, so it never looks like a red gym brand's primary button.
  destructive: 'border border-danger-text active:bg-danger-subtle',
};

const labels: Record<Variant, string> = {
  primary: 'text-primary-foreground',
  outline: 'text-foreground',
  destructive: 'text-danger-text',
};

/** Minimum 48 px tall: comfortable touch target (DESIGN.md). */
export function Button({
  children,
  onPress,
  variant = 'primary',
  loading = false,
  disabled = false,
}: {
  children: ReactNode;
  onPress?: () => void;
  variant?: Variant;
  loading?: boolean;
  disabled?: boolean;
}) {
  const { palette } = useTheme();
  const inactive = disabled || loading;

  return (
    <Pressable
      accessibilityRole="button"
      accessibilityState={{ disabled: inactive, busy: loading }}
      disabled={inactive}
      onPress={onPress}
      className={`min-h-12 flex-row items-center justify-center gap-2 rounded-md px-5 ${containers[variant]} ${inactive ? 'opacity-50' : ''}`}
    >
      {loading && <ActivityIndicator color={variant === 'primary' ? palette['--brand-on-primary'] : palette['--color-text-primary']} />}
      <Text className={`font-inter-semibold text-base ${labels[variant]}`}>{children}</Text>
    </Pressable>
  );
}
