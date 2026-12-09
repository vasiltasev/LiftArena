import type { OnboardingStep } from '@liftarena/shared/api';

/**
 * The onboarding wizard's steps in order (design/screens.md, "Onboarding wizard"). The keys are the API's checklist
 * keys (GET /onboarding), so the stepper and the dashboard checklist show the same state.
 */
export const setupSteps = ['details', 'branding', 'location', 'catalog', 'payments', 'waiver', 'staff'] as const;
export type SetupStep = (typeof setupSteps)[number];

export function isSetupStep(value: string | undefined): value is SetupStep {
  return (setupSteps as readonly string[]).includes(value ?? '');
}

export function statusOf(steps: OnboardingStep[] | undefined, step: SetupStep) {
  return steps?.find((s) => s.key === step)?.status;
}

export const setupPath = (gymId: string, step: SetupStep) => `/setup/${gymId}/${step}`;
