import { Toaster as Sonner } from 'sonner';
import { useTheme } from '@/theme/ThemeProvider';

/** Toasts for results of actions (saved, failed). Follows the app's light/dark mode. */
export function Toaster() {
  const { mode } = useTheme();
  return <Sonner theme={mode} richColors closeButton position="bottom-right" />;
}
