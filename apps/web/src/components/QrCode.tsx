import QRCode from 'qrcode';
import { useEffect, useState } from 'react';
import { cn } from 'cn';

/**
 * A QR code drawn as SVG in the browser (the `qrcode` package, MIT). Always dark on white with a quiet zone, whatever the
 * theme: scanners need the contrast (DESIGN.md: the QR card is always white).
 */
export function QrCode({ value, label, className }: { value: string; label: string; className?: string }) {
  const [svg, setSvg] = useState<string | null>(null);
  useEffect(() => {
    let cancelled = false;
    void QRCode.toString(value, { type: 'svg', margin: 2, errorCorrectionLevel: 'M', color: { dark: '#000000', light: '#FFFFFF' } }).then((markup) => {
      if (!cancelled) {
        setSvg(markup);
      }
    });
    return () => {
      cancelled = true;
    };
  }, [value]);

  return svg ? (
    <img src={`data:image/svg+xml;utf8,${encodeURIComponent(svg)}`} alt={label} className={cn('rounded-md bg-white', className)} />
  ) : (
    <div role="img" aria-label={label} className={cn('rounded-md bg-white', className)} />
  );
}
