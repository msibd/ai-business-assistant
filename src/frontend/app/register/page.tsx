"use client";

import { useState, type FormEvent } from "react";
import Link from "next/link";
import { useSearchParams } from "next/navigation";
import { AuthLayout } from "@/components/auth-layout";
import { Field, FormMessage } from "@/components/form";
import { Button } from "@/components/ui/button";
import { api, ApiError } from "@/lib/api";
import { safeNextPath } from "@/lib/auth";
import { Loading, useRedirectIfSignedIn } from "@/lib/guards";
import { useI18n } from "@/lib/i18n";

export default function RegisterPage() {
  const { t, locale, errorMessage } = useI18n();
  const search = useSearchParams();
  const deciding = useRedirectIfSignedIn();
  const [fullName, setFullName] = useState("");
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [error, setError] = useState<unknown>(null);
  const [done, setDone] = useState(false);
  const [busy, setBusy] = useState(false);

  const next = safeNextPath(search.get("next"));

  async function onSubmit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await api.register({ fullName, email, password, locale });
      setDone(true);
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  }

  if (deciding) return <Loading />;

  if (done) {
    return (
      <AuthLayout title={t.register.doneTitle}>
        <p className="text-base text-muted-foreground">{t.register.doneBody}</p>
        <Link href={`/login${next ? `?next=${encodeURIComponent(next)}` : ""}`} className="mt-6 text-sm text-primary underline-offset-4 hover:underline">
          {t.common.backToSignIn}
        </Link>
      </AuthLayout>
    );
  }

  const fieldError = (field: string) => (error instanceof ApiError ? error.fieldError(field) : undefined);

  return (
    <AuthLayout title={t.register.title}>
      <form onSubmit={onSubmit} className="grid gap-4" noValidate>
        <Field label={t.common.fullName} autoComplete="name" required value={fullName} onChange={(e) => setFullName(e.target.value)} error={fieldError("fullName")} />
        <Field label={t.common.email} type="email" autoComplete="email" required value={email} onChange={(e) => setEmail(e.target.value)} error={fieldError("email")} />
        <Field
          label={t.common.password}
          type="password"
          autoComplete="new-password"
          minLength={10}
          required
          hint={t.register.passwordHint}
          value={password}
          onChange={(e) => setPassword(e.target.value)}
          error={fieldError("password")}
        />
        <FormMessage>{error ? errorMessage(error) : null}</FormMessage>
        <Button type="submit" size="lg" className="h-10 text-base" disabled={busy}>
          {t.register.submit}
        </Button>
      </form>
      <p className="mt-6 text-sm text-muted-foreground">
        {t.register.haveAccount}{" "}
        <Link href={`/login${next ? `?next=${encodeURIComponent(next)}` : ""}`} className="text-primary underline-offset-4 hover:underline">
          {t.login.title}
        </Link>
      </p>
    </AuthLayout>
  );
}
