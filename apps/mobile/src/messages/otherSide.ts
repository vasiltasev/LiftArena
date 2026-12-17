import type { TFunction } from 'i18next';
import type { ConversationResponse } from '@liftarena/shared/api';

/** Who I talk to: the gym's reception, the trainer, or (when I'm the staff member) the member. */
export function otherSide(c: ConversationResponse, gymName: string, t: TFunction, myGymUserId?: string): string {
  if (!c.staff) return t('mobile.messages.reception', { gym: gymName });
  return c.member.gymUserId === myGymUserId ? c.staff.name : c.member.name;
}
