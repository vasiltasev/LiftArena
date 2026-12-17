import { View } from 'react-native';

/**
 * A small bar chart drawn with plain views (#184): no chart library for a handful of bars. One fixed data colour (info),
 * never the gym's brand (DESIGN.md, Phase 4: a red brand made charts look like warnings). The newest value is labelled
 * in text, so the chart isn't read by colour or height alone.
 */
export function Bars({ values, label }: { values: number[]; label: string }) {
  if (values.length === 0) return null;
  const max = Math.max(...values);
  const min = Math.min(...values);
  // Start the scale a little below the lowest value, so a change of a few kilos is visible.
  const floor = min === max ? 0 : Math.max(0, min - (max - min) * 0.5);

  return (
    <View accessible accessibilityLabel={`${label}: ${values.join(', ')}`} className="h-28 flex-row items-end gap-1">
      {values.map((value, i) => (
        <View key={i} className="h-full flex-1 items-center justify-end">
          <View className="w-full rounded-t bg-info" style={{ height: `${Math.max(6, ((value - floor) / (max - floor || 1)) * 100)}%` }} />
        </View>
      ))}
    </View>
  );
}
