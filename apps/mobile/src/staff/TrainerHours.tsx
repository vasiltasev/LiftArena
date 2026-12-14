import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Text, View } from 'react-native';
import { useGetStaffAvailability, type DayOfWeek } from '@liftarena/shared/api';
import { useSelectedGym } from '@/gym/SelectedGymProvider';

const week: DayOfWeek[] = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];

/**
 * Semi-personal training (#128, CLAUDE.md Module 3): no booking, members come during their trainer's working hours, so
 * the membership shows them (the trainer's weekly availability, only intervals valid today or later).
 */
export function TrainerHours({ trainerGymUserId }: { trainerGymUserId: string }) {
  const { t, i18n } = useTranslation();
  const { gym } = useSelectedGym();
  const [today] = useState(() => new Date().toISOString().slice(0, 10)); // read once: render must be pure
  const hours = useGetStaffAvailability(gym?.id ?? '', trainerGymUserId, { query: { enabled: Boolean(gym) } });
  const current = (hours.data ?? []).filter((h) => !h.validUntil || h.validUntil >= today);
  if (current.length === 0) return null;
  const dayName = (day: DayOfWeek) =>
    new Intl.DateTimeFormat(i18n.language === 'mk' ? 'mk-MK' : 'en-GB', { weekday: 'short', timeZone: 'UTC' }).format(new Date(Date.UTC(2024, 0, 1 + week.indexOf(day))));

  return (
    <View className="gap-1">
      <Text className="font-inter-medium text-sm text-foreground">{t('mobile.myPlan.trainerHours')}</Text>
      {week
        .filter((day) => current.some((h) => h.dayOfWeek === day))
        .map((day) => (
          <Text key={day} className="font-inter text-sm text-muted-foreground">
            {dayName(day)}{' '}
            {current
              .filter((h) => h.dayOfWeek === day)
              .sort((a, b) => a.startTimeLocal.localeCompare(b.startTimeLocal))
              .map((h) => `${h.startTimeLocal}–${h.endTimeLocal}`)
              .join(', ')}
          </Text>
        ))}
    </View>
  );
}
