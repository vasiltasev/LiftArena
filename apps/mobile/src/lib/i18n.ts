import AsyncStorage from '@react-native-async-storage/async-storage';
import { getLocales } from 'expo-localization';
import { createInstance } from 'i18next';
import { initReactI18next } from 'react-i18next';
import { defaultLanguage, languages, resources, type Language } from '@liftarena/shared/i18n';

/**
 * Macedonian + English, with the translations shared with the web app. First start follows the phone's language
 * (expo-localization), falling back to Macedonian; a choice made in Profile is remembered.
 */

const storageKey = 'liftarena.language';

export const i18n = createInstance();

export function isLanguage(value: unknown): value is Language {
  return typeof value === 'string' && (languages as readonly string[]).includes(value);
}

/** The phone's preferred languages in order; the first one we support wins. */
export function phoneLanguage(locales = getLocales()): Language {
  return locales.map((locale) => locale.languageCode).find(isLanguage) ?? defaultLanguage;
}

void i18n.use(initReactI18next).init({
  resources,
  lng: phoneLanguage(),
  fallbackLng: defaultLanguage,
  supportedLngs: [...languages],
  interpolation: { escapeValue: false },
  initAsync: false,
});

/** Applies the remembered choice (AsyncStorage is asynchronous, so this runs right after start). */
export async function restoreLanguage(): Promise<void> {
  const saved = await AsyncStorage.getItem(storageKey).catch(() => null);
  if (isLanguage(saved) && saved !== i18n.language) {
    await i18n.changeLanguage(saved);
  }
}

export async function setLanguage(language: Language): Promise<void> {
  await i18n.changeLanguage(language);
  await AsyncStorage.setItem(storageKey, language).catch(() => undefined);
}
