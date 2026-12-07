import { createInstance } from 'i18next';
import { initReactI18next } from 'react-i18next';
import { defaultLanguage, languages, resources, type Language } from '@liftarena/shared/i18n';

/**
 * Macedonian + English from day one. The translation files live in packages/shared so web and mobile use the same
 * text (and the same error-code translations). The choice is remembered per browser; first visit follows the
 * browser's language, falling back to Macedonian.
 */

const storageKey = 'liftarena.language';

export const i18n = createInstance();

export function isLanguage(value: unknown): value is Language {
  return typeof value === 'string' && (languages as readonly string[]).includes(value);
}

function initialLanguage(): Language {
  try {
    const saved = localStorage.getItem(storageKey);
    if (isLanguage(saved)) {
      return saved;
    }
  } catch {
    // storage blocked: fall through
  }

  const browser = typeof navigator !== 'undefined' ? navigator.language.slice(0, 2) : undefined;
  return isLanguage(browser) ? browser : defaultLanguage;
}

void i18n.use(initReactI18next).init({
  resources,
  lng: initialLanguage(),
  fallbackLng: defaultLanguage,
  supportedLngs: [...languages],
  interpolation: { escapeValue: false }, // React already escapes
  initAsync: false, // resources are bundled, so translations are ready before the first render
});

i18n.on('languageChanged', (language) => {
  document.documentElement.lang = language; // screen readers and hyphenation follow the UI language
  try {
    localStorage.setItem(storageKey, language);
  } catch {
    // storage blocked: the choice lasts for this tab only
  }
});

document.documentElement.lang = i18n.language;
