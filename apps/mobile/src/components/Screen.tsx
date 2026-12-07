import type { ReactNode } from 'react';
import { ScrollView, Text, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';

/** Page frame: safe areas (notch, home indicator), scrolling, standard padding and an optional title. */
export function Screen({ title, children }: { title?: string; children?: ReactNode }) {
  return (
    <SafeAreaView edges={['top']} className="flex-1 bg-canvas">
      <ScrollView contentContainerClassName="gap-4 p-4">
        {title && (
          <Text accessibilityRole="header" className="font-inter-bold text-2xl text-foreground">
            {title}
          </Text>
        )}
        {children}
      </ScrollView>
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
