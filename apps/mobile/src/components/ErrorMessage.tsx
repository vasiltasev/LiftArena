import { CircleAlert } from 'lucide-react-native';
import { useTranslation } from 'react-i18next';
import { Text, View } from 'react-native';
import { ApiError } from '@liftarena/shared/api';
import { errorKey } from '@liftarena/shared/i18n';
import { useTheme } from '@/theme/ThemeProvider';
import { Button } from './Button';

/**
 * A failed request in the member's language: the ProblemDetails `code` is translated (same texts as the web app),
 * never the server's English message. Icon + text, never colour alone.
 */
export function ErrorMessage({ error, onRetry }: { error: unknown; onRetry?: () => void }) {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const apiError = error instanceof ApiError ? error : undefined;

  return (
    <View accessibilityRole="alert" className="gap-3 rounded-lg bg-danger-subtle p-4">
      <View className="flex-row items-start gap-3">
        <CircleAlert size={20} color={palette['--color-status-danger-text']} />
        <Text className="flex-1 font-inter-medium text-base text-danger-text">{t(errorKey(apiError?.code))}</Text>
      </View>
      {apiError?.traceId && <Text className="font-inter text-xs text-danger-text opacity-70">{apiError.traceId}</Text>}
      {onRetry && (
        <Button variant="outline" onPress={onRetry}>
          {t('common.retry')}
        </Button>
      )}
    </View>
  );
}
