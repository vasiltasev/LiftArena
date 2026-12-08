import type { ReactNode } from 'react';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card';

/** The frame of every sign-in / registration page: one centred card with a real <h1>. */
export function AuthCard({ title, description, children, wide = false }: { title: string; description?: string; children: ReactNode; wide?: boolean }) {
  return (
    <section className={`mx-auto flex px-4 py-10 sm:py-12 ${wide ? 'max-w-2xl' : 'max-w-md'}`}>
      <Card className="w-full">
        <CardHeader>
          <CardTitle>
            <h1 className="font-heading text-2xl font-bold">{title}</h1>
          </CardTitle>
          {description && <CardDescription>{description}</CardDescription>}
        </CardHeader>
        <CardContent>{children}</CardContent>
      </Card>
    </section>
  );
}
