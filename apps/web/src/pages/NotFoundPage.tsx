import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button } from '@/components/ui/button';

export default function NotFoundPage() {
  const { t } = useTranslation();

  return (
    <main className="flex min-h-dvh flex-col items-center justify-center gap-4 p-6 text-center">
      <p className="font-mono text-sm text-subtle">404</p>
      <h1 className="text-3xl font-bold">{t('notFound.title')}</h1>
      <Button variant="outline" asChild>
        <Link to="/">{t('notFound.back')}</Link>
      </Button>
    </main>
  );
}
