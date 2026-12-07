import { cn } from 'cn';

/** Placeholder block while data loads (DESIGN.md: loading states use skeletons, not spinners). */
export function Skeleton({ className }: { className?: string }) {
  return <div aria-hidden className={cn('animate-pulse rounded-md bg-muted', className)} />;
}
