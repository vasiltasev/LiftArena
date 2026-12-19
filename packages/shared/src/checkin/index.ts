/**
 * Rotating QR codes (#40, ADR 0006): the format both apps make and the API's `QrCodes` class checks.
 * code = "version.gymUserId.window.E.signature" (T for the staff time clock), window = Unix seconds / 30,
 * signature = first 16 bytes of HMAC-SHA256(secret, "gymUserId.window.E"), base64url; gymUserId without dashes.
 * Signing is left to each app (the phone uses @noble/hashes offline, the web the browser's Web Crypto); everything
 * else lives here, so the format is written once. The test vector is shared with the C# tests.
 */
export const windowSeconds = 30;

const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_';

export function fromBase64Url(text: string): Uint8Array {
  const bytes: number[] = [];
  let buffer = 0;
  let bits = 0;
  for (const char of text) {
    const value = alphabet.indexOf(char);
    if (value < 0) throw new Error('Not base64url');
    buffer = (buffer << 6) | value;
    bits += 6;
    if (bits >= 8) {
      bits -= 8;
      bytes.push((buffer >> bits) & 0xff);
    }
  }
  return Uint8Array.from(bytes);
}

export function toBase64Url(bytes: Uint8Array): string {
  let text = '';
  let buffer = 0;
  let bits = 0;
  for (const byte of bytes) {
    buffer = (buffer << 8) | byte;
    bits += 8;
    while (bits >= 6) {
      bits -= 6;
      text += alphabet[(buffer >> bits) & 0x3f];
    }
    buffer &= (1 << bits) - 1; // keep only the bits not written yet
  }
  if (bits > 0) text += alphabet[(buffer << (6 - bits)) & 0x3f];
  return text;
}

export function windowAt(epochMs: number): number {
  return Math.floor(epochMs / 1000 / windowSeconds);
}

/** Seconds until the next code. */
export function secondsLeft(epochMs: number): number {
  return windowSeconds - (Math.floor(epochMs / 1000) % windowSeconds);
}

/** "E" lets someone in; "T" clocks a staff member in or out (#131). The signature covers it. */
export type CodePurpose = 'E' | 'T';

const compact = (gymUserId: string) => gymUserId.replaceAll('-', '').toLowerCase();

/** The bytes to sign with HMAC-SHA256. */
export function codeMessage(gymUserId: string, window: number, purpose: CodePurpose = 'E'): Uint8Array {
  return new TextEncoder().encode(`${compact(gymUserId)}.${window}.${purpose}`);
}

/** The finished code from the HMAC (only its first 16 bytes are used). */
export function formatCode(version: number, gymUserId: string, window: number, purpose: CodePurpose, mac: Uint8Array): string {
  return `${version}.${compact(gymUserId)}.${window}.${purpose}.${toBase64Url(mac.slice(0, 16))}`;
}
