import { useMutation, useQueryClient } from '@tanstack/react-query';
import { router } from 'expo-router';
import { Check } from 'lucide-react-native';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, TextInput, View } from 'react-native';
import { getGetMyWaiverQueryKey, signWaiver, useGetMe, useGetMyWaiver } from '@liftarena/shared/api';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { SignaturePad, type DrawnSignature } from '@/components/SignaturePad';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { useTheme } from '@/theme/ThemeProvider';

/**
 * Signing the gym's waiver on the phone (#39): read the text, type your name, draw your signature; under 18 a parent or
 * guardian types their name and signs too. Required before the first entry.
 */
export default function SignWaiver() {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const queryClient = useQueryClient();
  const { gym } = useSelectedGym();
  const gymId = gym?.id ?? '';
  const status = useGetMyWaiver(gymId, { query: { enabled: Boolean(gymId) } });
  const me = useGetMe();
  const [name, setName] = useState<string | null>(null);
  const [guardian, setGuardian] = useState('');
  const [signature, setSignature] = useState<DrawnSignature | null>(null);
  const [guardianSignature, setGuardianSignature] = useState<DrawnSignature | null>(null);
  const [agreed, setAgreed] = useState(false);
  const [drawing, setDrawing] = useState(false);
  const signedName = name ?? (me.data ? `${me.data.firstName} ${me.data.lastName}` : '');
  const active = status.data?.active;
  const isMinor = status.data?.isMinor ?? false;
  const ready = Boolean(active && agreed && signedName.trim() && signature && (!isMinor || (guardian.trim() && guardianSignature)));

  const sign = useMutation({
    mutationFn: () =>
      signWaiver(gymId, {
        templateId: active!.id,
        signedName,
        signature,
        guardianName: isMinor ? guardian : null,
        guardianSignature: isMinor ? guardianSignature : null,
      }),
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: getGetMyWaiverQueryKey(gymId) });
      router.back();
    },
  });

  const input = 'min-h-12 rounded-md border border-strong bg-surface px-3 font-inter text-base text-foreground';
  return (
    <Screen back title={t('waiver.signTitle')} subtitle={gym?.name} scrollEnabled={!drawing}>
      {status.isError && <ErrorMessage error={status.error} onRetry={() => void status.refetch()} />}
      {active && (
        <>
          <View className="gap-2 rounded-lg border border-border bg-surface p-4">
            <Text accessibilityRole="header" className="font-inter-semibold text-lg text-foreground">
              {active.title}
            </Text>
            <Text className="font-inter text-base leading-6 text-foreground">{active.body}</Text>
          </View>

          <View className="gap-2">
            <Text className="font-inter-medium text-sm text-foreground">{t('waiver.typedName')}</Text>
            <TextInput accessibilityLabel={t('waiver.typedName')} value={signedName} onChangeText={setName} className={input} />
          </View>
          <SignaturePad label={t('mobile.waiver.yourSignature')} onChange={setSignature} onDrawingChange={setDrawing} />

          {isMinor && (
            <View className="gap-3 rounded-lg bg-info-subtle p-3">
              <Text className="font-inter text-sm text-info-text">{t('waiver.guardianHint')}</Text>
              <TextInput
                accessibilityLabel={t('waiver.guardianName')}
                placeholder={t('waiver.guardianName')}
                placeholderTextColor={palette['--color-text-secondary']}
                value={guardian}
                onChangeText={setGuardian}
                className={input}
              />
              <SignaturePad label={t('mobile.waiver.guardianSignature')} onChange={setGuardianSignature} onDrawingChange={setDrawing} />
            </View>
          )}

          <Pressable
            accessibilityRole="checkbox"
            accessibilityState={{ checked: agreed }}
            onPress={() => setAgreed(!agreed)}
            className="min-h-12 flex-row items-center gap-3"
          >
            <View className={`size-6 items-center justify-center rounded border ${agreed ? 'border-primary bg-primary' : 'border-strong'}`}>
              {agreed && <Check size={16} color={palette['--brand-on-primary']} />}
            </View>
            <Text className="flex-1 font-inter text-base text-foreground">{t('waiver.agree')}</Text>
          </Pressable>

          {sign.isError && <ErrorMessage error={sign.error} />}
          <Button onPress={() => sign.mutate()} disabled={!ready} loading={sign.isPending}>
            {t('waiver.sign')}
          </Button>
        </>
      )}
    </Screen>
  );
}
