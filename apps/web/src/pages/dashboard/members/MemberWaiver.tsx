import { CircleAlert, CircleCheck, FileSignature, FileText } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { useGetMemberWaiver } from '@liftarena/shared/api';
import { formatDate, type Language } from '@liftarena/shared/format';
import { Skeleton } from '@/components/Skeleton';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';

/** The member's waiver on the member detail (#39): signed or not, which version, and the signed PDF. */
export function MemberWaiver({ gymId, gymUserId }: { gymId: string; gymUserId: string }) {
  const { t, i18n } = useTranslation();
  const status = useGetMemberWaiver(gymId, gymUserId, { query: { enabled: Boolean(gymId) } });
  return (
    <Card>
      <CardHeader>
        <CardTitle className="flex items-center gap-2">
          <FileSignature aria-hidden className="size-4" />
          <h2 className="text-lg font-semibold">{t('members.waiver')}</h2>
        </CardTitle>
      </CardHeader>
      <CardContent className="space-y-2 text-sm">
        {status.isPending && <Skeleton className="h-10 w-full" />}
        {status.data && !status.data.active && <p className="text-muted-foreground">{t('waiver.gymHasNone')}</p>}
        {status.data?.active && status.data.needsSignature && (
          <p className="flex items-center gap-2 text-warning-text">
            <CircleAlert aria-hidden className="size-4" />
            {t('waiver.notSigned')}
          </p>
        )}
        {status.data?.signed && (
          <>
            {!status.data.needsSignature && (
              <p className="flex items-center gap-2 text-success-text">
                <CircleCheck aria-hidden className="size-4" />
                {t('waiver.signedOn', { version: status.data.signed.version, date: formatDate(status.data.signed.signedAt.slice(0, 10), i18n.language as Language) })}
              </p>
            )}
            {status.data.signed.guardianName && <p className="text-muted-foreground">{t('waiver.guardianSigned', { name: status.data.signed.guardianName })}</p>}
            {status.data.signed.pdfUrl && (
              <a href={status.data.signed.pdfUrl} target="_blank" rel="noreferrer" className="inline-flex items-center gap-1 underline underline-offset-2">
                <FileText aria-hidden className="size-4" />
                {t('waiver.openPdf')}
              </a>
            )}
          </>
        )}
      </CardContent>
    </Card>
  );
}
