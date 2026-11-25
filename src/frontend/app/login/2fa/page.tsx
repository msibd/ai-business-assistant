"use client";

import { useState, type FormEvent } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { AuthLayout } from "@/components/auth-layout";
import { Field, FormMessage } from "@/components/form";
import { Button } from "@/components/ui/button";
import { api, resetCsrfToken } from "@/lib/api";
import { homePathFor, safeNextPath, useAuth } from "@/lib/auth";
import { useI18n } from "@/lib/i18n";

export default function TwoFactorLoginPage() {
  const { t, errorMessage } = useI18n();
  const { refresh } = useAuth();
  const router = useRouter();
  const search = useSearchParams();
  const [code, setCode] = useState("");
  const [recovery, setRecovery] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  async function onSubmit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await api.loginTwoFactor(code.trim(), recovery);
      resetCsrfToken();
      const me = await refresh();
      if (me) router.replace(safeNextPath(search.get("next")) ?? homePathFor(me));
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  }

  return (
    <AuthLayout title={t.twoFactor.title}>
      <form onSubmit={onSubmit} className="grid gap-4" noValidate>
        <Field
          label={t.twoFactor.code}
          hint={recovery ? t.twoFactor.recoveryHint : t.twoFactor.hint}
          inputMode={recovery ? "text" : "numeric"}
          autoComplete="one-time-code"
          maxLength={recovery ? 32 : 6}
          required
          autoFocus
          value={code}
          onChange={(e) => setCode(e.target.value)}
        />
        <FormMessage>{error ? errorMessage(error) : null}</FormMessage>
        <Button type="submit" size="lg" className="h-10 text-base" disabled={busy}>
          {t.twoFactor.submit}
        </Button>
        <Button
          type="button"
          variant="link"
          className="justify-start px-0"
          onClick={() => {
            setRecovery(!recovery);
            setCode("");
            setError(null);
          }}
        >
          {recovery ? t.twoFactor.useApp : t.twoFactor.useRecovery}
        </Button>
      </form>
      <Link href="/login" className="mt-4 text-sm text-primary underline-offset-4 hover:underline">
        {t.common.backToSignIn}
      </Link>
    </AuthLayout>
  );
}
