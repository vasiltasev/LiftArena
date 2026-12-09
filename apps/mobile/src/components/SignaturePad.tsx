import { useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, View, type GestureResponderEvent, type LayoutChangeEvent } from 'react-native';
import Svg, { Path } from 'react-native-svg';
import { useTheme } from '@/theme/ThemeProvider';

/** What the API takes: the pad's size and each stroke as SVG path data ("M x y L x y ..."). */
export interface DrawnSignature {
  width: number;
  height: number;
  strokes: string[];
}

const round = (n: number) => Math.round(n * 10) / 10;

/**
 * A drawn signature (#39), on react-native-svg (already in the app through the icons), so no extra native module.
 * Strokes are kept as path data with move / line commands only; the server checks them and builds the SVG itself.
 * While a finger is down the screen's scrolling is paused (onDrawingChange), so signing doesn't scroll the page.
 */
export function SignaturePad({
  label,
  onChange,
  onDrawingChange,
}: {
  label: string;
  onChange: (signature: DrawnSignature | null) => void;
  onDrawingChange?: (drawing: boolean) => void;
}) {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const [strokes, setStrokes] = useState<string[]>([]);
  const [current, setCurrent] = useState('');
  const size = useRef({ width: 0, height: 0 });
  const live = useRef('');

  const finish = () => {
    onDrawingChange?.(false);
    if (live.current.includes('L')) {
      const next = [...strokes, live.current];
      setStrokes(next);
      onChange({ width: Math.round(size.current.width), height: Math.round(size.current.height), strokes: next });
    }
    live.current = '';
    setCurrent('');
  };

  const point = (event: GestureResponderEvent) => `${round(event.nativeEvent.locationX)} ${round(event.nativeEvent.locationY)}`;

  const clear = () => {
    setStrokes([]);
    onChange(null);
  };

  return (
    <View className="gap-2">
      <View className="flex-row items-center justify-between">
        <Text className="font-inter-medium text-sm text-foreground">{label}</Text>
        {strokes.length > 0 && (
          <Pressable accessibilityRole="button" onPress={clear} className="min-h-10 justify-center px-2">
            <Text className="font-inter-medium text-sm text-foreground underline">{t('mobile.waiver.clear')}</Text>
          </Pressable>
        )}
      </View>
      <View
        accessibilityLabel={label}
        accessibilityHint={t('mobile.waiver.drawHint')}
        onLayout={(e: LayoutChangeEvent) => {
          size.current = { width: e.nativeEvent.layout.width, height: e.nativeEvent.layout.height };
        }}
        className="h-40 overflow-hidden rounded-lg border border-strong bg-white"
        // The View's own responder props: it claims the touch and keeps it while the finger moves.
        onStartShouldSetResponder={() => true}
        onMoveShouldSetResponder={() => true}
        onResponderTerminationRequest={() => false}
        onResponderGrant={(event) => {
          onDrawingChange?.(true);
          live.current = `M ${point(event)}`;
          setCurrent(live.current);
        }}
        onResponderMove={(event) => {
          live.current += ` L ${point(event)}`;
          setCurrent(live.current);
        }}
        onResponderRelease={finish}
        onResponderTerminate={finish}
      >
        {/* Always dark ink on white, in both themes: it's a signature on paper. */}
        <Svg width="100%" height="100%">
          {[...strokes, current].filter(Boolean).map((d, i) => (
            <Path key={i} d={d} stroke="#111111" strokeWidth={3} fill="none" strokeLinecap="round" strokeLinejoin="round" />
          ))}
        </Svg>
        {strokes.length === 0 && !current && (
          <Text pointerEvents="none" className="absolute bottom-3 left-3 font-inter text-sm" style={{ color: palette['--color-text-secondary'] }}>
            {t('mobile.waiver.drawHint')}
          </Text>
        )}
      </View>
    </View>
  );
}
