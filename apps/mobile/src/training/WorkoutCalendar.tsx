import { router } from 'expo-router';
import { ChevronLeft, ChevronRight } from 'lucide-react-native';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, View } from 'react-native';
import { useGetMyWorkoutDays } from '@liftarena/shared/api';
import { useTheme } from '@/theme/ThemeProvider';

const pad = (n: number) => String(n).padStart(2, '0');
const iso = (year: number, month: number, day: number) => `${year}-${pad(month + 1)}-${pad(day)}`;

/**
 * A month of workouts (#204): days with a workout are filled, today is outlined, and tapping a filled day opens its
 * workout (the first one when there were two). Months start on Monday; names come from the language's Intl data.
 */
export function WorkoutCalendar({ today = new Date() }: { today?: Date }) {
  const { t, i18n } = useTranslation();
  const { palette } = useTheme();
  const [month, setMonth] = useState(() => ({ year: today.getFullYear(), month: today.getMonth() }));
  const daysInMonth = new Date(month.year, month.month + 1, 0).getDate();
  const from = iso(month.year, month.month, 1);
  const to = iso(month.year, month.month, daysInMonth);
  const days = useGetMyWorkoutDays({ from, to });
  const firstOf = new Map<string, string>();
  for (const d of days.data ?? []) {
    if (!firstOf.has(d.date)) firstOf.set(d.date, d.workoutId);
  }

  const locale = i18n.language === 'mk' ? 'mk-MK' : 'en-GB';
  const title = new Intl.DateTimeFormat(locale, { month: 'long', year: 'numeric' }).format(new Date(month.year, month.month, 1));
  const weekdays = Array.from({ length: 7 }, (_, i) => new Intl.DateTimeFormat(locale, { weekday: 'narrow' }).format(new Date(2024, 0, 1 + i))); // 1 Jan 2024 was a Monday
  const lead = (new Date(month.year, month.month, 1).getDay() + 6) % 7; // empty cells before the 1st (Monday first)
  const todayIso = iso(today.getFullYear(), today.getMonth(), today.getDate());
  const isCurrent = month.year === today.getFullYear() && month.month === today.getMonth();
  const shift = (by: number) => setMonth((m) => ({ year: m.year + Math.floor((m.month + by) / 12), month: (((m.month + by) % 12) + 12) % 12 }));
  const cells = [...Array.from({ length: lead }, () => null), ...Array.from({ length: daysInMonth }, (_, i) => i + 1)];

  return (
    <View className="gap-2 rounded-lg border border-border bg-surface p-3">
      <View className="flex-row items-center justify-between">
        <Pressable accessibilityRole="button" accessibilityLabel={t('mobile.workouts.calendar.previous')} onPress={() => shift(-1)} className="h-11 w-11 items-center justify-center">
          <ChevronLeft size={22} color={palette['--color-text-primary']} />
        </Pressable>
        <Text accessibilityRole="header" className="font-inter-semibold text-base capitalize text-foreground">
          {title}
        </Text>
        <Pressable
          accessibilityRole="button"
          accessibilityLabel={t('mobile.workouts.calendar.next')}
          accessibilityState={{ disabled: isCurrent }}
          disabled={isCurrent}
          onPress={() => shift(1)}
          className={`h-11 w-11 items-center justify-center ${isCurrent ? 'opacity-40' : ''}`}
        >
          <ChevronRight size={22} color={palette['--color-text-primary']} />
        </Pressable>
      </View>
      <View className="flex-row">
        {weekdays.map((w, i) => (
          <Text key={i} className="flex-1 text-center font-inter text-xs text-muted-foreground">
            {w}
          </Text>
        ))}
      </View>
      <View className="flex-row flex-wrap">
        {cells.map((day, i) => {
          if (day === null) return <View key={`e${i}`} className="aspect-square w-[14.28%]" />;
          const date = iso(month.year, month.month, day);
          const workout = firstOf.get(date);
          const label = new Intl.DateTimeFormat(locale, { day: 'numeric', month: 'long' }).format(new Date(month.year, month.month, day));
          return (
            <View key={date} className="aspect-square w-[14.28%] p-0.5">
              <Pressable
                accessibilityRole={workout ? 'button' : 'text'}
                accessibilityLabel={workout ? t('mobile.workouts.calendar.workoutOn', { date: label }) : label}
                disabled={!workout}
                onPress={() => workout && router.push({ pathname: '/workouts/[id]', params: { id: workout } })}
                className={`flex-1 items-center justify-center rounded-md ${workout ? 'bg-primary' : ''} ${date === todayIso ? 'border-2 border-strong' : ''}`}
              >
                <Text className={`font-inter text-sm ${workout ? 'font-inter-semibold text-primary-foreground' : 'text-foreground'}`}>{day}</Text>
              </Pressable>
            </View>
          );
        })}
      </View>
      <Text className="font-inter text-xs text-muted-foreground">{t('mobile.workouts.calendar.count', { count: firstOf.size })}</Text>
    </View>
  );
}
