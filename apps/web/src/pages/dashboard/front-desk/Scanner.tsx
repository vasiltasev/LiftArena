import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Camera, CameraOff, ScanLine } from 'lucide-react';
import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  getGetOccupancyQueryKey,
  getListCheckInsQueryKey,
  manualCheckIn,
  scanCheckIn,
  type CheckInResponse,
} from '@liftarena/shared/api';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';

/** How long a result stays up before the desk is ready for the next person (design/screens.md: 3 s). */
export const resultSeconds = 3;

/**
 * Check-ins from this desk (#41, #43): scans (camera or USB scanner) and "Check in" by name share one result card.
 * The same code seen again by the camera within a few seconds is ignored (it sees it 10× a second).
 */
export function useDeskCheckIn(gymId: string, locationId: string | undefined, serviceId: string | undefined) {
  const queryClient = useQueryClient();
  const [result, setResult] = useState<CheckInResponse | null>(null);
  const timer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const show = (answer: CheckInResponse) => {
    setResult(answer);
    if (timer.current) clearTimeout(timer.current);
    timer.current = setTimeout(() => setResult(null), resultSeconds * 1000);
    if (locationId) {
      void queryClient.invalidateQueries({ queryKey: getListCheckInsQueryKey(gymId, { locationId }) });
      void queryClient.invalidateQueries({ queryKey: getGetOccupancyQueryKey(gymId, locationId) });
    }
  };
  useEffect(() => () => {
    if (timer.current) clearTimeout(timer.current);
  }, []);

  const scan = useMutation({
    mutationFn: (code: string) => scanCheckIn(gymId, { code, locationId: locationId!, serviceId: serviceId ?? null }),
    meta: { handlesErrors: true },
    onSuccess: show,
  });
  const manual = useMutation({
    mutationFn: (gymUserId: string) => manualCheckIn(gymId, { gymUserId, locationId: locationId!, serviceId: serviceId ?? null }),
    meta: { handlesErrors: true },
    onSuccess: show,
  });
  return { result, scan, manual, error: scan.error ?? manual.error };
}

/** `kiosk`: the camera starts at once and stays on, and the field is only for USB scanners (no button). */
export function Scanner({ onCode, busy, kiosk = false }: { onCode: (code: string) => void; busy: boolean; kiosk?: boolean }) {
  const { t } = useTranslation();
  const [typed, setTyped] = useState('');
  const [camera, setCamera] = useState(kiosk);
  const [cameraError, setCameraError] = useState(false);
  const field = useRef<HTMLInputElement>(null);
  const video = useRef<HTMLVideoElement>(null);
  const last = useRef({ code: '', at: 0 });

  const submit = (code: string) => {
    const trimmed = code.trim();
    if (!trimmed) return;
    const now = Date.now();
    if (trimmed === last.current.code && now - last.current.at < resultSeconds * 1000) return;
    last.current = { code: trimmed, at: now };
    onCode(trimmed);
  };
  // The camera callback is created once; it reads the latest submit through this ref.
  const submitRef = useRef(submit);
  useEffect(() => {
    submitRef.current = submit;
  });

  useEffect(() => {
    if (!camera || !video.current) return;
    let stopped = false;
    let scanner: { destroy: () => void } | null = null;
    void (async () => {
      try {
        // Loaded only when the camera is switched on: most desks use a USB scanner.
        const { default: QrScanner } = await import('qr-scanner');
        if (stopped || !video.current) return;
        const instance = new QrScanner(video.current, (found) => submitRef.current(found.data), {
          returnDetailedScanResult: true,
          highlightScanRegion: true,
          maxScansPerSecond: 5,
        });
        scanner = instance;
        await instance.start();
      } catch {
        setCameraError(true);
        setCamera(false);
      }
    })();
    return () => {
      stopped = true;
      scanner?.destroy();
    };
  }, [camera]);

  return (
    <div className="space-y-3">
      {/* USB scanners type the code and press Enter: this field keeps the focus between people. */}
      <form
        className="flex gap-2"
        onSubmit={(e) => {
          e.preventDefault();
          submit(typed);
          setTyped('');
          field.current?.focus();
        }}
      >
        <div className="relative flex-1">
          <ScanLine aria-hidden className="absolute left-3 top-1/2 size-4 -translate-y-1/2 text-muted-foreground" />
          <Input
            ref={field}
            autoFocus
            aria-label={t('checkin.codeField')}
            placeholder={t('checkin.codePlaceholder')}
            value={typed}
            onChange={(e) => setTyped(e.target.value)}
            className="pl-9 font-mono"
            autoComplete="off"
          />
        </div>
        {!kiosk && (
          <Button type="submit" disabled={busy || !typed.trim()}>
            {t('checkin.checkCode')}
          </Button>
        )}
      </form>
      {!kiosk && (
      <Button
        variant="outline"
        onClick={() => {
          setCameraError(false);
          setCamera(!camera);
        }}
      >
        {camera ? <CameraOff aria-hidden /> : <Camera aria-hidden />}
        {camera ? t('checkin.cameraOff') : t('checkin.cameraOn')}
      </Button>
      )}
      {cameraError && (
        <p role="alert" className="text-sm text-danger-text">
          {t('checkin.cameraError')}
        </p>
      )}
      {camera && <video ref={video} className="aspect-video w-full max-w-md rounded-lg bg-black" muted playsInline aria-label={t('checkin.cameraView')} />}
    </div>
  );
}
