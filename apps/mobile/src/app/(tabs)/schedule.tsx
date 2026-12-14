import { router } from "expo-router";
import { CalendarCheck } from "lucide-react-native";
import { useState } from "react";
import { useTranslation } from "react-i18next";
import { Pressable, Text, View } from "react-native";
import {
  useGetClassSessions,
  useGetClassTypes,
  useGetLocations,
  useGetMyBookings,
  useGetMyWaitlist,
  type ClassSessionResponse,
} from "@liftarena/shared/api";
import { formatTime, type Language } from "@liftarena/shared/format";
import { ErrorMessage } from "@/components/ErrorMessage";
import { AppointmentsPane } from "@/schedule/AppointmentsPane";
import { Screen } from "@/components/Screen";
import { useSelectedGym } from "@/gym/SelectedGymProvider";
import { addDays, window, zonedDate } from "@/schedule/days";
import { useTheme } from "@/theme/ThemeProvider";

const DAYS = 7;

/**
 * Schedule → Classes (#123, design/screens.md, mockups p2): the next 7 days, a day at a time, all of the gym's
 * locations. Each class says what matters before tapping: booked, spots left, full, cancelled, or how many more people
 * it needs to run. Appointments (#126) are the second segment; facilities join with #127.
 */
export default function Schedule() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const { palette } = useTheme();
  const { gym } = useSelectedGym();
  const gymId = gym?.id ?? "";
  const locations = useGetLocations(gymId, {
    query: { enabled: Boolean(gym) },
  });
  const zone =
    locations.data?.find((l) => l.isActive)?.timeZone ?? "Europe/Skopje";
  const today = zonedDate(new Date(), zone);
  const [day, setDay] = useState(today);
  const [typeId, setTypeId] = useState("");
  const [segment, setSegment] = useState<"classes" | "appointments">("classes");
  const sessions = useGetClassSessions(gymId, window(today, DAYS), {
    query: { enabled: Boolean(gym) },
  });
  const types = useGetClassTypes(gymId, undefined, {
    query: { enabled: Boolean(gym) },
  });
  const mine = useGetMyBookings(gymId, { query: { enabled: Boolean(gym) } });
  const booked = new Set(
    (mine.data ?? [])
      .filter((b) => b.status === "Booked")
      .map((b) => b.classSessionId),
  );
  const waiting = new Map(
    (
      useGetMyWaitlist(gymId, { query: { enabled: Boolean(gym) } }).data ?? []
    ).map((e) => [e.classSessionId, e.position]),
  );
  const shown = (sessions.data ?? [])
    .filter(
      (s) =>
        zonedDate(s.startsAt, zone) === day &&
        (!typeId || s.classTypeId === typeId),
    )
    .sort((a, b) => a.startsAt.localeCompare(b.startsAt));
  const type = (id: string) => types.data?.find((c) => c.id === id);
  const days = Array.from({ length: DAYS }, (_, i) => addDays(today, i));
  const weekday = (date: string) =>
    new Intl.DateTimeFormat(language === "mk" ? "mk-MK" : "en-GB", {
      weekday: "short",
      timeZone: "UTC",
    }).format(new Date(`${date}T00:00:00Z`));

  const state = (s: ClassSessionResponse): { text: string; tone: string } => {
    const left = s.capacity - s.bookedCount;
    if (s.status === "Cancelled")
      return {
        text: t("mobile.schedule.cancelled"),
        tone: "bg-danger-subtle text-danger-text",
      };
    if (booked.has(s.id))
      return {
        text: t("mobile.schedule.booked"),
        tone: "bg-success-subtle text-success-text",
      };
    if (waiting.has(s.id))
      return {
        text: t("mobile.schedule.waitlistBadge", {
          position: waiting.get(s.id),
        }),
        tone: "bg-info-subtle text-info-text",
      };
    if (left <= 0)
      return {
        text: t("mobile.schedule.full"),
        tone: "bg-muted text-muted-foreground",
      };
    if (s.minParticipants != null && s.bookedCount < s.minParticipants)
      return {
        text: t("mobile.schedule.needsMore", {
          count: s.minParticipants - s.bookedCount,
        }),
        tone: "bg-info-subtle text-info-text",
      };
    return {
      text: t("mobile.schedule.left", { count: left }),
      tone:
        left <= 3
          ? "bg-warning-subtle text-warning-text"
          : "bg-muted text-muted-foreground",
    };
  };

  return (
    <Screen title={t("mobile.tabs.schedule")}>
      <View
        accessibilityRole="tablist"
        className="flex-row rounded-lg bg-muted p-1"
      >
        {(["classes", "appointments"] as const).map((value) => (
          <Pressable
            key={value}
            accessibilityRole="tab"
            accessibilityState={{ selected: segment === value }}
            onPress={() => setSegment(value)}
            className={`flex-1 items-center rounded-md py-2 ${segment === value ? "bg-surface" : ""}`}
          >
            <Text
              className={`text-sm ${segment === value ? "font-inter-semibold text-foreground" : "font-inter text-muted-foreground"}`}
            >
              {t(`mobile.schedule.segments.${value}`)}
            </Text>
          </Pressable>
        ))}
      </View>
      <Pressable
        accessibilityRole="button"
        onPress={() =>
          router.push(segment === "classes" ? "/bookings" : "/appointments")
        }
        className="flex-row items-center gap-2 self-end"
      >
        <CalendarCheck size={18} color={palette["--brand-primary"]} />
        <Text className="font-inter-medium text-sm text-primary">
          {t(
            segment === "classes"
              ? "mobile.schedule.myBookings"
              : "mobile.appointments.mine",
          )}
        </Text>
      </Pressable>
      {segment === "appointments" ? (
        <AppointmentsPane />
      ) : (
        <>
          <View
            accessibilityRole="tablist"
            className="flex-row justify-between"
          >
            {days.map((d) => (
              <Pressable
                key={d}
                accessibilityRole="tab"
                accessibilityState={{ selected: d === day }}
                accessibilityLabel={`${weekday(d)} ${Number(d.slice(8))}`}
                onPress={() => setDay(d)}
                className={`w-11 items-center rounded-xl py-2 ${d === day ? "bg-primary" : ""}`}
              >
                <Text
                  className={`font-inter text-xs ${d === day ? "text-primary-foreground" : "text-muted-foreground"}`}
                >
                  {weekday(d)}
                </Text>
                <Text
                  className={`font-inter-semibold text-base ${d === day ? "text-primary-foreground" : "text-foreground"}`}
                >
                  {Number(d.slice(8))}
                </Text>
              </Pressable>
            ))}
          </View>
          {(types.data?.length ?? 0) > 1 && (
            <View className="flex-row flex-wrap gap-2">
              {[
                { id: "", name: t("mobile.schedule.allClasses") },
                ...(types.data ?? []),
              ].map((c) => (
                <Pressable
                  key={c.id}
                  accessibilityRole="button"
                  accessibilityState={{ selected: typeId === c.id }}
                  onPress={() => setTypeId(c.id)}
                  className={`rounded-full border px-3 py-1.5 ${typeId === c.id ? "border-inverse bg-inverse" : "border-strong"}`}
                >
                  <Text
                    className={`font-inter text-sm ${typeId === c.id ? "text-on-inverse" : "text-foreground"}`}
                  >
                    {c.name}
                  </Text>
                </Pressable>
              ))}
            </View>
          )}
          {sessions.isError && (
            <ErrorMessage
              error={sessions.error}
              onRetry={() => void sessions.refetch()}
            />
          )}
          {sessions.isSuccess && shown.length === 0 && (
            <Text className="font-inter text-base text-muted-foreground">
              {t("mobile.schedule.noClasses")}
            </Text>
          )}
          {shown.map((s) => {
            const kind = type(s.classTypeId);
            const badge = state(s);
            const location =
              (locations.data?.length ?? 0) > 1
                ? locations.data?.find((l) => l.id === s.locationId)?.name
                : null;
            return (
              <Pressable
                key={s.id}
                accessibilityRole="button"
                onPress={() =>
                  router.push({ pathname: "/class/[id]", params: { id: s.id } })
                }
                className="flex-row items-center gap-3 overflow-hidden rounded-lg border border-border bg-surface py-3 pl-4 pr-3"
              >
                <View
                  className="absolute bottom-0 left-0 top-0 w-1"
                  style={{
                    backgroundColor:
                      kind?.color ?? palette["--color-text-muted"],
                  }}
                />
                <Text className="w-12 font-inter-medium text-sm text-foreground">
                  {formatTime(s.startsAt, language, zone)}
                </Text>
                <View className="flex-1">
                  <Text
                    className={`font-inter-semibold text-base text-foreground ${s.status === "Cancelled" ? "line-through" : ""}`}
                  >
                    {kind?.name ?? "…"}
                  </Text>
                  <Text
                    className="font-inter text-sm text-muted-foreground"
                    numberOfLines={1}
                  >
                    {t("catalog.minutes", {
                      count: Math.round(
                        (Date.parse(s.endsAt) - Date.parse(s.startsAt)) / 60000,
                      ),
                    })}
                    {location ? ` · ${location}` : ""}
                  </Text>
                </View>
                <Text
                  className={`overflow-hidden rounded-full px-2 py-0.5 font-inter-medium text-xs ${badge.tone}`}
                >
                  {badge.text}
                </Text>
              </Pressable>
            );
          })}
        </>
      )}
    </Screen>
  );
}
