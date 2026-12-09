/**
 * Suggests a gym address (/g/{slug}) from the gym's name, as the onboarding wizard does while the owner types. Gym
 * names in North Macedonia are often Cyrillic, but slugs stay Latin (CLAUDE.md), so Macedonian letters are
 * transliterated the way people write them in Latin on phones ("ќ" → "kj", "ж" → "zh"). A few Serbian / Bulgarian /
 * Russian letters are covered too. Latin accents are dropped ("Č" → "c"). The owner can always edit the result; the API
 * decides whether it is valid and free.
 */
const cyrillic: Record<string, string> = {
  а: 'a', б: 'b', в: 'v', г: 'g', д: 'd', ѓ: 'gj', е: 'e', ж: 'zh', з: 'z', ѕ: 'dz', и: 'i', ј: 'j', к: 'k', л: 'l',
  љ: 'lj', м: 'm', н: 'n', њ: 'nj', о: 'o', п: 'p', р: 'r', с: 's', т: 't', ќ: 'kj', у: 'u', ф: 'f', х: 'h', ц: 'c',
  ч: 'ch', џ: 'dzh', ш: 'sh',
  // Neighbours (Serbian, Bulgarian, Russian), for names written in those alphabets.
  ђ: 'dj', ћ: 'c', й: 'j', щ: 'sht', ъ: 'a', ь: '', ю: 'ju', я: 'ja', ы: 'y', э: 'e', ё: 'e', і: 'i', ї: 'ji', є: 'je',
};

export const slugMaxLength = 50;

export function slugFromName(name: string): string {
  const latin = [...name.toLowerCase()].map((char) => cyrillic[char] ?? char).join('');
  const slug = latin
    .normalize('NFD')
    .replace(/[̀-ͯ]/g, '') // accents split off by NFD
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-+|-+$/g, '');
  if (slug.length <= slugMaxLength) {
    return slug;
  }
  // Too long: cut at the last whole word that fits, so the address doesn't end in half a word.
  const cut = slug.slice(0, slugMaxLength);
  const lastHyphen = cut.lastIndexOf('-');
  return lastHyphen > 2 ? cut.slice(0, lastHyphen) : cut.replace(/-+$/, '');
}
