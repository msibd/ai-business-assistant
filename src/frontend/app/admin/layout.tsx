"use client";

import type { ReactNode } from "react";
import Link from "next/link";
import { ShieldAlert } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Loading, useRequireAuth } from "@/lib/guards";
import { useI18n } from "@/lib/i18n";

/**
 * Platform super admin area. The UI check here is only for a friendly message: the API itself refuses every
 * /admin call unless the account is a platform admin with two-step sign-in on.
 */
export default function AdminLayout({ children }: { children: ReactNode }) {
  const me = useRequireAuth();
  const { t } = useI18n();
  const a = t.admin;

  if (!me) return <Loading />;

  if (!me.isPlatformAdmin) {
    return (
      <main className="mx-auto flex min-h-dvh max-w-md flex-col justify-center gap-4 px-6">
        <p className="text-lg">{a.notAllowed}</p>
        <Link href="/" className="text-primary underline-offset-4 hover:underline">{t.shell.home}</Link>
      </main>
    );
  }

  if (!me.twoFactorEnabled) {
    return (
      <main className="mx-auto flex min-h-dvh max-w-md flex-col justify-center gap-4 px-6">
        <ShieldAlert className="size-8 text-marigold" aria-hidden />
        <p className="text-lg">{a.needs2fa}</p>
        <Button render={<Link href="/account/security" />} nativeButton={false}>{a.enable2fa}</Button>
      </main>
    );
  }

  return (
    <div className="min-h-dvh">
      <header className="flex items-center justify-between border-b bg-card px-4 py-3 sm:px-8">
        <Link href="/admin" className="font-semibold">{a.title}</Link>
        <Link href="/" className="text-sm text-muted-foreground hover:underline">{t.shell.home}</Link>
      </header>
      <main className="px-4 py-6 sm:px-8 lg:py-10">
        <div className="mx-auto max-w-6xl">{children}</div>
      </main>
    </div>
  );
}
