import { ChevronRight } from 'lucide-react-native';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, View } from 'react-native';
import type { EntitlementResponse, PublicOfferResponse } from '@liftarena/shared/api';
import { formatMoney, type Language } from '@liftarena/shared/format';
import { useTheme } from '@/theme/ThemeProvider';

/** "Every month", "Valid for 30 days". */
export function useBillingText() {
  const { t } = useTranslation();
  return (offer: PublicOfferResponse) =>
    offer.billingType === 'Recurring'
      ? t(offer.interval === 'Year' ? 'gymPage.everyYear' : 'gymPage.everyMonth')
      : t('gymPage.validDays', { count: offer.validityDays ?? 0 });
}

/** "Gym access · unlimited", "Sauna · 4 a month", "Personal training · 12 in total". */
export function useAllowanceText() {
  const { t } = useTranslation();
  return (e: EntitlementResponse) =>
    e.allowanceType === 'Unlimited'
      ? t('mobile.offers.unlimited')
      : e.allowanceType === 'Total'
        ? t('mobile.offers.total', { count: e.quantity ?? 0 })
        : t(`mobile.offers.per${e.period ?? 'Month'}`, { count: e.quantity ?? 0 });
}

/** An offer as members see it (gym preview, offers list). Pressable when it leads to the offer's page. */
export function OfferCard({ offer, language, onPress }: { offer: PublicOfferResponse; language: Language; onPress?: () => void }) {
  const billing = useBillingText();
  const { palette } = useTheme();
  const body = (
    <>
      <View className="flex-1 gap-1">
        <Text className="font-inter-semibold text-base text-foreground">{offer.name}</Text>
        <Text className="font-inter-bold text-xl text-foreground">{formatMoney(offer.price, language)}</Text>
        <Text className="font-inter text-sm text-muted-foreground">{billing(offer)}</Text>
        <Text className="font-inter text-sm text-foreground">{offer.entitlements.map((e) => e.serviceName).join(' · ')}</Text>
      </View>
      {onPress && <ChevronRight size={20} color={palette['--color-text-secondary']} />}
    </>
  );
  return onPress ? (
    <Pressable accessibilityRole="button" onPress={onPress} className="flex-row items-center gap-3 rounded-lg border border-border bg-surface p-4">
      {body}
    </Pressable>
  ) : (
    <View className="flex-row items-center gap-3 rounded-lg border border-border bg-surface p-4">{body}</View>
  );
}
