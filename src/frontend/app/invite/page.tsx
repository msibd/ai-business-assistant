"use client";

import { useState } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { AuthLayout } from "@/components/auth-layout";
import { FormMessage } from "@/components/form";
import { Button } from "@/components/ui/button";
import { api } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { Loading } from "@/lib/guards";
import { useI18n } from "@/lib/i18n";

/** Invitation link target: signed-out visitors sign in or register first and come back here. */
export default function InvitePage() {
  const { t, errorMessage } = useI18n();
  const { me, refresh } = useAuth();
  const router = useRouter();
  const search = useSearchParams();
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  const token = search.get("token") ?? "";
  const here = `/invite?token=${encodeURIComponent(token)}`;

  async function accept() {
    setBusy(true);
    setError(null);
    try {
      const result = await api.acceptInvitation(token);
      await refresh();
      router.replace(`/o/${result.slug}`);
    } catch (err) {
      setError(err);
      setBusy(false);
    }
  }

  if (me === undefined) return <Loading />;

  return (
    <AuthLayout title={t.invite.title}>
      {me === null ? (
        <div className="grid gap-4">
          <p className="text-muted-foreground">{t.invite.signInFirst}</p>
          <Button nativeButton={false} render={<Link href={`/login?next=${encodeURIComponent(here)}`} />} size="lg" className="h-10 text-base">
            {t.login.submit}
          </Button>
          <Button nativeButton={false} render={<Link href={`/register?next=${encodeURIComponent(here)}`} />} variant="outline" size="lg" className="h-10 text-base">
            {t.login.register}
          </Button>
        </div>
      ) : (
        <div className="grid gap-4">
          <p className="text-muted-foreground">{me.email}</p>
          <FormMessage>{error ? errorMessage(error) : null}</FormMessage>
          <Button onClick={accept} size="lg" className="h-10 text-base" disabled={busy || !token}>
            {busy ? t.invite.accepting : t.invite.accept}
          </Button>
        </div>
      )}
    </AuthLayout>
  );
}
