"use client";

import { useState, type FormEvent } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { AuthLayout } from "@/components/auth-layout";
import { Field, FormMessage } from "@/components/form";
import { Button } from "@/components/ui/button";
import { api, ApiError, resetCsrfToken } from "@/lib/api";
import { homePathFor, safeNextPath, useAuth } from "@/lib/auth";
import { Loading, useRedirectIfSignedIn } from "@/lib/guards";
import { useI18n } from "@/lib/i18n";

export default function LoginPage() {
  const { t, errorMessage } = useI18n();
  const { refresh } = useAuth();
  const router = useRouter();
  const search = useSearchParams();
  const deciding = useRedirectIfSignedIn();

  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [error, setError] = useState<unknown>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const next = safeNextPath(search.get("next"));

  async function onSubmit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    setNotice(null);
    try {
      const result = await api.login(email, password);
      resetCsrfToken(); // the session (or pending 2FA step) changed
      if (result.requiresTwoFactor) {
        router.push(`/login/2fa${next ? `?next=${encodeURIComponent(next)}` : ""}`);
        return;
      }
      const me = await refresh();
      if (me) router.replace(next ?? homePathFor(me));
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  }

  async function resendVerification() {
    try {
      await api.resendVerification(email);
      setError(null);
      setNotice(t.login.resent);
    } catch (err) {
      setError(err);
    }
  }

  if (deciding) return <Loading />;

  const notConfirmed = error instanceof ApiError && error.code === "email_not_confirmed";

  return (
    <AuthLayout title={t.login.title}>
      <form onSubmit={onSubmit} className="grid gap-4" noValidate>
        <Field label={t.common.email} type="email" autoComplete="email" required value={email} onChange={(e) => setEmail(e.target.value)} />
        <Field
          label={t.common.password}
          type="password"
          autoComplete="current-password"
          required
          value={password}
          onChange={(e) => setPassword(e.target.value)}
        />
        <FormMessage>{error ? errorMessage(error) : null}</FormMessage>
        <FormMessage tone="success">{notice}</FormMessage>
        {notConfirmed && (
          <Button type="button" variant="link" className="justify-start px-0" onClick={resendVerification}>
            {t.login.resend}
          </Button>
        )}
        <Button type="submit" size="lg" className="h-10 text-base" disabled={busy}>
          {t.login.submit}
        </Button>
      </form>
      <div className="mt-6 grid gap-2 text-sm">
        <Link href="/forgot-password" className="text-primary underline-offset-4 hover:underline">
          {t.login.forgot}
        </Link>
        <p className="text-muted-foreground">
          {t.login.noAccount}{" "}
          <Link href={`/register${next ? `?next=${encodeURIComponent(next)}` : ""}`} className="text-primary underline-offset-4 hover:underline">
            {t.login.register}
          </Link>
        </p>
      </div>
    </AuthLayout>
  );
}
