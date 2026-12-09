import { slugSchema } from '@liftarena/shared/validation';

/**
 * The gym address in a scanned QR code (#27). The reception poster holds the public page's web address
 * (https://…/g/{slug}), so phones without the app open the page; the app's own scanner reads the same code. The app's
 * link scheme (liftarena://g/{slug}) works too. Anything else (another QR code entirely) gives null.
 */
export function slugFromGymLink(text: string): string | null {
  const match = /^(?:https?:\/\/[^/\s]+|liftarena:\/)\/g\/([^/?#\s]+)\/?(?:[?#].*)?$/i.exec(text.trim());
  const slug = match?.[1]?.toLowerCase();
  return slug && slugSchema.safeParse(slug).success ? slug : null;
}
