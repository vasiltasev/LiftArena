import { useTranslation } from 'react-i18next';
import { languages } from '@liftarena/shared/i18n';
import { cn } from 'cn';

/** Two-option toggle (MK / EN). Each option is written in its own language, so people find theirs. */
export function LanguageSwitcher() {
  const { t, i18n } = useTranslation();

  return (
    <div role="group" aria-label={t('language.label')} className="inline-flex rounded-md border border-input p-0.5">
      {languages.map((language) => (
        <button
          key={language}
          type="button"
          lang={language}
          aria-pressed={i18n.language === language}
          title={t(`language.${language}`)}
          onClick={() => void i18n.changeLanguage(language)}
          className={cn(
            'rounded-sm px-2 py-1 text-xs font-semibold uppercase outline-none focus-visible:ring-2 focus-visible:ring-ring',
            i18n.language === language ? 'bg-muted text-foreground' : 'text-muted-foreground hover:text-foreground',
          )}
        >
          {language}
        </button>
      ))}
    </div>
  );
}
