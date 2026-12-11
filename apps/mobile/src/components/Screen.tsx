import { router } from 'expo-router';
import { ChevronLeft } from 'lucide-react-native';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { KeyboardAvoidingView, Platform, Pressable, ScrollView, Text, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { useTheme } from '@/theme/ThemeProvider';

/**
 * Page frame: safe areas (notch, home indicator), scrolling that stays clear of the keyboard, standard padding, an
 * optional title and an optional back button (pushed screens such as account settings).
 */
/** `scrollEnabled: false` pauses scrolling, e.g. while a finger draws on a signature pad. */
export function Screen({
  title,
  subtitle,
  back,
  scrollEnabled = true,
  children,
}: {
  title?: string;
  subtitle?: string;
  back?: boolean;
  scrollEnabled?: boolean;
  children?: ReactNode;
}) {
  const { t } = useTranslation();
  const { palette, headingFont } = useTheme();
  return (
    <SafeAreaView edges={['top']} className="flex-1 bg-canvas">
      <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : undefined} className="flex-1">
        <ScrollView contentContainerClassName="gap-4 p-4 pb-10" keyboardShouldPersistTaps="handled" scrollEnabled={scrollEnabled}>
          {back && (
            <Pressable
              accessibilityRole="button"
              accessibilityLabel={t('common.back')}
              onPress={() => (router.canGoBack() ? router.back() : router.replace('/'))}
              className="-ml-2 min-h-10 flex-row items-center self-start pr-3"
            >
              <ChevronLeft size={24} color={palette['--color-text-primary']} />
              <Text className="font-inter-medium text-base text-foreground">{t('common.back')}</Text>
            </Pressable>
          )}
          {title && (
            <Text accessibilityRole="header" style={{ fontFamily: headingFont }} className="text-2xl text-foreground">
              {title}
            </Text>
          )}
          {subtitle && <Text className="font-inter text-base text-muted-foreground">{subtitle}</Text>}
          {children}
        </ScrollView>
      </KeyboardAvoidingView>
    </SafeAreaView>
  );
}

export function Placeholder({ text }: { text: string }) {
  return (
    <View className="rounded-lg border border-border bg-surface p-4">
      <Text className="font-inter text-base text-muted-foreground">{text}</Text>
    </View>
  );
}

/** A success / info message with an icon, never colour alone. */
export function Notice({ icon, text, tone = 'success' }: { icon: ReactNode; text: string; tone?: 'success' | 'info' }) {
  return (
    <View accessibilityRole="alert" className={`flex-row items-start gap-3 rounded-lg p-4 ${tone === 'success' ? 'bg-success-subtle' : 'bg-info-subtle'}`}>
      {icon}
      <Text className={`flex-1 font-inter text-base ${tone === 'success' ? 'text-success-text' : 'text-info-text'}`}>{text}</Text>
    </View>
  );
}

/** A tappable row in a settings list: icon, label, chevron. */
export function ListRow({ icon, label, onPress, destructive }: { icon: ReactNode; label: string; onPress: () => void; destructive?: boolean }) {
  return (
    <Pressable accessibilityRole="button" onPress={onPress} className="min-h-14 flex-row items-center gap-3 px-4 active:bg-muted">
      {icon}
      <Text className={`flex-1 font-inter-medium text-base ${destructive ? 'text-danger-text' : 'text-foreground'}`}>{label}</Text>
    </Pressable>
  );
}
