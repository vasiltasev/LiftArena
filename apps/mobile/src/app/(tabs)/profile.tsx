import { router } from 'expo-router';
import { useTranslation } from 'react-i18next';
import { languages, type Language } from '@liftarena/shared/i18n';
import { Button } from '@/components/Button';
import { Screen } from '@/components/Screen';
import { Segmented } from '@/components/Segmented';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { setLanguage } from '@/lib/i18n';
import { useTheme, type ThemePreference } from '@/theme/ThemeProvider';

/** Profile placeholder with the settings the scaffold needs: language, theme, switch gym. */
export default function Profile() {
  const { t, i18n } = useTranslation();
  const { preference, setPreference } = useTheme();
  const { clearGym } = useSelectedGym();

  const themeOptions = (['light', 'dark', 'system'] as const).map((value) => ({ value, label: t(`theme.${value}`) }));
  const languageOptions = languages.map((value) => ({ value, label: t(`language.${value}`) }));

  return (
    <Screen title={t('mobile.tabs.profile')}>
      <Segmented<Language>
        label={t('language.label')}
        options={languageOptions}
        value={i18n.language as Language}
        onChange={(language) => void setLanguage(language)}
      />
      <Segmented<ThemePreference> label={t('theme.label')} options={themeOptions} value={preference} onChange={setPreference} />
      <Button
        variant="outline"
        onPress={() => {
          void clearGym().then(() => router.replace('/choose-gym'));
        }}
      >
        {t('mobile.switchGym')}
      </Button>
    </Screen>
  );
}
