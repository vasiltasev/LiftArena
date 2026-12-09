import { router } from 'expo-router';
import { Building2, ChevronRight, MapPin } from 'lucide-react-native';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ActivityIndicator, Image, Pressable, Text, TextInput, View } from 'react-native';
import { useSearchGyms } from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { useTheme } from '@/theme/ThemeProvider';

/** The value after typing stopped for `delay` ms, so the search doesn't run on every letter. */
function useDebounced(value: string, delay: number): string {
  const [debounced, setDebounced] = useState(value);
  useEffect(() => {
    const timer = setTimeout(() => setDebounced(value), delay);
    return () => clearTimeout(timer);
  }, [value, delay]);
  return debounced;
}

/**
 * Find a gym by name or city (#27). The API lists only gyms that are open for members. Tapping one opens its preview,
 * where the person can join.
 */
export default function FindGym() {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const [text, setText] = useState('');
  const query = useDebounced(text.trim(), 350);
  const results = useSearchGyms({ search: query || undefined }, { query: { staleTime: 30_000 } });

  return (
    <Screen back title={t('mobile.findGym.title')}>
      <TextInput
        accessibilityLabel={t('mobile.findGym.searchLabel')}
        placeholder={t('mobile.findGym.placeholder')}
        placeholderTextColor={palette['--color-text-secondary']}
        value={text}
        onChangeText={setText}
        autoCorrect={false}
        returnKeyType="search"
        className="min-h-12 rounded-md border border-strong bg-surface px-3 font-inter text-base text-foreground"
      />
      {results.isFetching && <ActivityIndicator color={palette['--brand-primary']} />}
      {results.isError && <ErrorMessage error={results.error} onRetry={() => void results.refetch()} />}
      {results.data?.items.length === 0 && <Text className="font-inter text-base text-muted-foreground">{t('mobile.findGym.none')}</Text>}
      {results.data && results.data.items.length > 0 && (
        <View className="overflow-hidden rounded-lg border border-border bg-surface">
          {results.data.items.map((gym, index) => (
            <Pressable
              key={gym.id}
              accessibilityRole="button"
              onPress={() => router.push(`/g/${gym.slug}`)}
              className={`min-h-16 flex-row items-center gap-3 px-4 py-3 active:bg-muted ${index > 0 ? 'border-t border-border' : ''}`}
            >
              {gym.logoUrl ? (
                <Image source={{ uri: gym.logoUrl }} accessibilityIgnoresInvertColors className="size-10 rounded-md" resizeMode="contain" />
              ) : (
                <Building2 size={24} color={palette['--color-text-secondary']} />
              )}
              <View className="flex-1">
                <Text className="font-inter-semibold text-base text-foreground">{gym.name}</Text>
                {gym.cities.length > 0 && (
                  <View className="flex-row items-center gap-1">
                    <MapPin size={14} color={palette['--color-text-secondary']} />
                    <Text className="font-inter text-sm text-muted-foreground" numberOfLines={1}>
                      {gym.cities.join(', ')}
                    </Text>
                  </View>
                )}
              </View>
              <ChevronRight size={20} color={palette['--color-text-secondary']} />
            </Pressable>
          ))}
        </View>
      )}
    </Screen>
  );
}
