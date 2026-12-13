import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Plus, X } from 'lucide-react-native';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Pressable, Switch, Text, TextInput, View } from 'react-native';
import {
  getGetStaffAvailabilityQueryKey,
  getGetStaffProfileQueryKey,
  getGetStaffServicesQueryKey,
  setStaffAvailability,
  setStaffProfile,
  setStaffServices,
  useGetLocations,
  useGetMyGymAccess,
  useGetServices,
  useGetStaffAvailability,
  useGetStaffProfile,
  useGetStaffServices,
  type AvailabilityDto,
  type DayOfWeek,
  type StaffProfileResponse,
} from '@liftarena/shared/api';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { OptionList } from '@/components/OptionList';
import { Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { useTheme } from '@/theme/ThemeProvider';

const weekdays: DayOfWeek[] = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];
const byWeek = (a: AvailabilityDto, b: AvailabilityDto) =>
  weekdays.indexOf(a.dayOfWeek) - weekdays.indexOf(b.dayOfWeek) || a.startTimeLocal.localeCompare(b.startTimeLocal);
const time = /^([01]\d|2[0-3]):[0-5]\d$/;

/**
 * My staff profile (#121, design/screens.md → staff Profile): what members see about me (bio, specialties, bookable),
 * the appointment services I give, and my weekly hours. The full trainer app (Today, My members, Requests) comes with
 * #128; until then staff reach this from the Profile tab.
 */
export default function StaffProfileScreen() {
  const { t } = useTranslation();
  const { gym } = useSelectedGym();
  const gymId = gym?.id ?? '';
  const access = useGetMyGymAccess(gymId, { query: { enabled: Boolean(gym) } });
  const me = access.data?.gymUserId ?? '';
  const profile = useGetStaffProfile(gymId, me, { query: { enabled: Boolean(me) } });

  return (
    <Screen title={t('mobile.staff.title')} subtitle={gym?.name} back>
      {(access.isError || profile.isError) && <ErrorMessage error={access.error ?? profile.error} onRetry={() => void profile.refetch()} />}
      {profile.data && (
        <>
          <ProfileSection key={profile.data.gymUserId} gymId={gymId} profile={profile.data} />
          <ServicesSection gymId={gymId} gymUserId={me} />
          <HoursSection gymId={gymId} profile={profile.data} />
        </>
      )}
    </Screen>
  );
}

function Section({ title, hint, children }: { title: string; hint?: string; children: React.ReactNode }) {
  return (
    <View className="gap-3 rounded-lg border border-border bg-surface p-4">
      <Text accessibilityRole="header" className="font-inter-semibold text-lg text-foreground">
        {title}
      </Text>
      {hint && <Text className="font-inter text-sm text-muted-foreground">{hint}</Text>}
      {children}
    </View>
  );
}

function ProfileSection({ gymId, profile }: { gymId: string; profile: StaffProfileResponse }) {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const queryClient = useQueryClient();
  const [bio, setBio] = useState(profile.bio ?? '');
  const [specialties, setSpecialties] = useState(profile.specialties);
  const [next, setNext] = useState('');
  const [isBookable, setIsBookable] = useState(profile.isBookable);
  const [saved, setSaved] = useState(false);
  const add = () => {
    const value = next.trim();
    if (value && specialties.length < 10 && !specialties.some((s) => s.toLowerCase() === value.toLowerCase())) {
      setSpecialties([...specialties, value]);
    }
    setNext('');
  };
  const save = useMutation({
    mutationFn: () => setStaffProfile(gymId, profile.gymUserId, { bio: bio.trim() || null, specialties, isBookable }),
    meta: { handlesErrors: true },
    onSuccess: (updated) => {
      queryClient.setQueryData(getGetStaffProfileQueryKey(gymId, profile.gymUserId), updated);
      setSaved(true);
    },
  });
  const input = 'min-h-12 rounded-md border border-strong bg-surface px-3 font-inter text-base text-foreground';

  return (
    <Section title={t('staffDetail.profile')} hint={t('staffDetail.profileHint')}>
      <Text className="font-inter-medium text-sm text-foreground">{t('staffDetail.bio')}</Text>
      <TextInput
        accessibilityLabel={t('staffDetail.bio')}
        multiline
        maxLength={1000}
        value={bio}
        onChangeText={(value) => {
          setBio(value);
          setSaved(false);
        }}
        className={`${input} py-2`}
        style={{ minHeight: 96, textAlignVertical: 'top' }}
      />
      <Text className="font-inter-medium text-sm text-foreground">{t('staffDetail.specialties')}</Text>
      <View className="flex-row flex-wrap gap-2">
        {specialties.map((s) => (
          <Pressable
            key={s}
            accessibilityRole="button"
            accessibilityLabel={t('staffDetail.removeSpecialty', { name: s })}
            onPress={() => setSpecialties(specialties.filter((x) => x !== s))}
            className="flex-row items-center gap-1 rounded-full border border-strong px-3 py-1.5"
          >
            <Text className="font-inter text-sm text-foreground">{s}</Text>
            <X size={14} color={palette['--color-text-secondary']} />
          </Pressable>
        ))}
      </View>
      {specialties.length < 10 && (
        <View className="flex-row gap-2">
          <TextInput
            accessibilityLabel={t('staffDetail.newSpecialty')}
            placeholder={t('staffDetail.newSpecialty')}
            placeholderTextColor={palette['--color-text-muted']}
            maxLength={40}
            value={next}
            onChangeText={setNext}
            onSubmitEditing={add}
            className={`${input} flex-1`}
          />
          <Pressable accessibilityRole="button" accessibilityLabel={t('staffDetail.addSpecialty')} onPress={add} className="h-12 w-12 items-center justify-center rounded-md border border-strong">
            <Plus size={20} color={palette['--color-text-primary']} />
          </Pressable>
        </View>
      )}
      <View className="flex-row items-center justify-between gap-3">
        <View className="flex-1">
          <Text className="font-inter-medium text-base text-foreground">{t('staffDetail.bookable')}</Text>
          <Text className="font-inter text-sm text-muted-foreground">{t('staffDetail.bookableHint')}</Text>
        </View>
        <Switch accessibilityLabel={t('staffDetail.bookable')} value={isBookable} onValueChange={setIsBookable} />
      </View>
      {save.isError && <ErrorMessage error={save.error} />}
      <Button onPress={() => save.mutate()} loading={save.isPending}>
        {saved ? t('common.saved') : t('common.save')}
      </Button>
    </Section>
  );
}

function ServicesSection({ gymId, gymUserId }: { gymId: string; gymUserId: string }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const offered = useGetStaffServices(gymId, gymUserId, { query: { enabled: Boolean(gymUserId) } });
  const services = useGetServices(gymId, undefined, { query: { enabled: Boolean(gymId) } });
  const appointments = (services.data ?? []).filter((s) => s.kind === 'Appointment' && s.isActive);
  const ids = (offered.data ?? []).map((s) => s.serviceId);
  const save = useMutation({
    mutationFn: (serviceIds: string[]) => setStaffServices(gymId, gymUserId, { serviceIds }),
    meta: { handlesErrors: true },
    onSuccess: (updated) => queryClient.setQueryData(getGetStaffServicesQueryKey(gymId, gymUserId), updated),
  });

  return (
    <Section title={t('staffDetail.services')} hint={t('staffDetail.servicesHint')}>
      {services.isSuccess && appointments.length === 0 && <Text className="font-inter text-sm text-muted-foreground">{t('mobile.staff.noServices')}</Text>}
      {offered.isSuccess &&
        appointments.map((s) => (
          <View key={s.id} className="flex-row items-center justify-between gap-3">
            <View className="flex-1">
              <Text className="font-inter-medium text-base text-foreground">{s.name}</Text>
              <Text className="font-inter text-sm text-muted-foreground">
                {t('catalog.minutes', { count: s.durationMinutes ?? 60 })} · {t(s.requiresApproval ? 'staffDetail.approvalFirst' : 'staffDetail.instant')}
              </Text>
            </View>
            <Switch
              accessibilityLabel={s.name}
              value={ids.includes(s.id)}
              disabled={save.isPending}
              onValueChange={(on) => save.mutate(on ? [...ids, s.id] : ids.filter((id) => id !== s.id))}
            />
          </View>
        ))}
      {save.isError && <ErrorMessage error={save.error} />}
    </Section>
  );
}

function HoursSection({ gymId, profile }: { gymId: string; profile: StaffProfileResponse }) {
  const { t } = useTranslation();
  const week = useGetStaffAvailability(gymId, profile.gymUserId, { query: { enabled: Boolean(gymId) } });
  const locations = useGetLocations(gymId, { query: { enabled: Boolean(gymId) } });
  const work = (locations.data ?? []).filter((l) => l.isActive && (profile.roles.includes('Owner') || profile.locationIds.includes(l.id)));

  return (
    <Section title={t('staffDetail.availability')} hint={t('staffDetail.availabilityHint')}>
      {week.isError && <ErrorMessage error={week.error} onRetry={() => void week.refetch()} />}
      {week.isSuccess && locations.isSuccess && work.length === 0 && <Text className="font-inter text-sm text-muted-foreground">{t('mobile.staff.noLocations')}</Text>}
      {week.data && work.length > 0 && (
        <HoursEditor key={JSON.stringify(week.data)} gymId={gymId} gymUserId={profile.gymUserId} saved={week.data} locations={work} />
      )}
    </Section>
  );
}

function HoursEditor({
  gymId,
  gymUserId,
  saved,
  locations,
}: {
  gymId: string;
  gymUserId: string;
  saved: AvailabilityDto[];
  locations: { id: string; name: string }[];
}) {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const queryClient = useQueryClient();
  const [rows, setRows] = useState(saved);
  const [adding, setAdding] = useState(false);
  const [day, setDay] = useState<DayOfWeek>('Monday');
  const [locationId, setLocationId] = useState(locations[0]!.id);
  const [from, setFrom] = useState('09:00');
  const [to, setTo] = useState('17:00');
  const valid = time.test(from) && time.test(to) && from < to;
  const name = (id: string) => locations.find((l) => l.id === id)?.name ?? '…';
  const save = useMutation({
    mutationFn: () => setStaffAvailability(gymId, gymUserId, { intervals: [...rows].sort(byWeek) }),
    meta: { handlesErrors: true },
    onSuccess: (updated) => queryClient.setQueryData(getGetStaffAvailabilityQueryKey(gymId, gymUserId), updated),
  });
  const input = 'min-h-12 flex-1 rounded-md border border-strong bg-surface px-3 font-inter text-base text-foreground';
  const changed = JSON.stringify(rows) !== JSON.stringify(saved);

  return (
    <View className="gap-3">
      {rows.length === 0 && <Text className="font-inter text-sm text-muted-foreground">{t('staffDetail.noHours')}</Text>}
      {[...rows].sort(byWeek).map((r) => (
        <View key={`${r.dayOfWeek}-${r.startTimeLocal}-${r.locationId}-${r.validFrom ?? ''}`} className="flex-row items-center justify-between gap-3">
          <Text className="flex-1 font-inter text-base text-foreground">
            {t(`settings.days.${r.dayOfWeek}`)} {r.startTimeLocal}–{r.endTimeLocal}
            {locations.length > 1 ? ` · ${name(r.locationId)}` : ''}
          </Text>
          <Pressable
            accessibilityRole="button"
            accessibilityLabel={t('mobile.staff.removeHours', { day: t(`settings.days.${r.dayOfWeek}`), from: r.startTimeLocal, to: r.endTimeLocal })}
            onPress={() => setRows(rows.filter((x) => x !== r))}
            className="h-10 w-10 items-center justify-center"
          >
            <X size={18} color={palette['--color-text-secondary']} />
          </Pressable>
        </View>
      ))}
      {adding ? (
        <View className="gap-3 rounded-md border border-border p-3">
          <OptionList<DayOfWeek> label={t('mobile.staff.day')} options={weekdays.map((d) => ({ value: d, label: t(`settings.days.${d}`) }))} value={day} onChange={setDay} />
          {locations.length > 1 && (
            <OptionList label={t('spaces.location')} options={locations.map((l) => ({ value: l.id, label: l.name }))} value={locationId} onChange={setLocationId} />
          )}
          <View className="flex-row gap-3">
            <TextInput accessibilityLabel={t('staffDetail.from')} value={from} onChangeText={setFrom} placeholder="09:00" keyboardType="numbers-and-punctuation" maxLength={5} className={input} />
            <TextInput accessibilityLabel={t('staffDetail.to')} value={to} onChangeText={setTo} placeholder="17:00" keyboardType="numbers-and-punctuation" maxLength={5} className={input} />
          </View>
          {!valid && <Text className="font-inter text-sm text-danger-text">{t('errors.scheduling.availability_time_invalid')}</Text>}
          <Button
            variant="outline"
            disabled={!valid}
            onPress={() => {
              setRows([...rows, { locationId, dayOfWeek: day, startTimeLocal: from, endTimeLocal: to, validFrom: null, validUntil: null }]);
              setAdding(false);
            }}
          >
            {t('mobile.staff.addToWeek')}
          </Button>
        </View>
      ) : (
        <Button variant="outline" onPress={() => setAdding(true)}>
          {t('staffDetail.addHours')}
        </Button>
      )}
      {save.isError && <ErrorMessage error={save.error} />}
      {changed && (
        <Button onPress={() => save.mutate()} loading={save.isPending}>
          {t('staffDetail.saveHours')}
        </Button>
      )}
    </View>
  );
}
