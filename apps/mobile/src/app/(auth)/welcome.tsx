import { router } from 'expo-router';
import { Dumbbell } from 'lucide-react-native';
import { useTranslation } from 'react-i18next';
import { Text, View } from 'react-native';
import { languages, type Language } from '@liftarena/shared/i18n';
import { Button } from '@/components/Button';
import { Screen } from '@/components/Screen';
import { Segmented } from '@/components/Segmented';
import { DemoButtons } from '@/demo/demo';
import { setLanguage } from '@/lib/i18n';
import { useTheme } from '@/theme/ThemeProvider';

/** First screen (design/screens.md): language, sign in, register, and "Try the demo" when it's on (#207). In LiftArena's neutral brand: no gym chosen yet. */
export default function Welcome() {
  const { t, i18n } = useTranslation();
  const { palette } = useTheme();
  const languageOptions = languages.map((value) => ({ value, label: t(`language.${value}`) }));

  return (
    <Screen>
      <View className="items-center gap-4 pb-4 pt-12">
        <View className="h-20 w-20 items-center justify-center rounded-2xl bg-primary">
          <Dumbbell size={40} color={palette['--brand-on-primary']} />
        </View>
        <Text className="font-inter-bold text-3xl text-foreground">{t('common.appName')}</Text>
        <Text accessibilityRole="header" className="text-center font-inter-semibold text-xl text-foreground">
          {t('auth.welcomeTitle')}
        </Text>
        <Text className="text-center font-inter text-base text-muted-foreground">{t('auth.welcomeBody')}</Text>
      </View>
      <Segmented<Language>
        label={t('language.label')}
        options={languageOptions}
        value={i18n.language as Language}
        onChange={(language) => void setLanguage(language)}
      />
      <Button onPress={() => router.push('/sign-in')}>{t('common.signIn')}</Button>
      <Button variant="outline" onPress={() => router.push('/register')}>
        {t('auth.createAccount')}
      </Button>
      <DemoButtons />
    </Screen>
  );
}
