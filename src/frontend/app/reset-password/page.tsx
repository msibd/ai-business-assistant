"use client";

import { useState, type FormEvent } from "react";
import Link from "next/link";
import { useSearchParams } from "next/navigation";
import { AuthLayout } from "@/components/auth-layout";
import { Field, FormMessage } from "@/components/form";
import { Button } from "@/components/ui/button";
import { api, ApiError } from "@/lib/api";
import { useI18n } from "@/lib/i18n";

export default function ResetPasswordPage() {
  const { t, errorMessage } = useI18n();
  const search = useSearchParams();
  const [password, setPassword] = useState("");
  const [error, setError] = useState<unknown>(null);
  const [done, setDone] = useState(false);
  const [busy, setBusy] = useState(false);

  const email = search.get("email") ?? "";
  const token = search.get("token") ?? "";

  async function onSubmit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await api.resetPassword(email, token, password);
      setDone(true);
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  }

  return (
    <AuthLayout title={t.reset.title}>
      {done ? (
        <FormMessage tone="success">{t.reset.done}</FormMessage>
      ) : (
        <form onSubmit={onSubmit} className="grid gap-4" noValidate>
          <p className="text-muted-foreground">{email}</p>
          <Field
            label={t.reset.newPassword}
            type="password"
            autoComplete="new-password"
            minLength={10}
            required
            hint={t.register.passwordHint}
            value={password}
            onChange={(e) => setPassword(e.target.value)}
            error={error instanceof ApiError ? error.fieldError("newPassword") : undefined}
          />
          <FormMessage>{error ? errorMessage(error) : null}</FormMessage>
          <Button type="submit" size="lg" className="h-10 text-base" disabled={busy || !token}>
            {t.reset.submit}
          </Button>
        </form>
      )}
      <Link href="/login" className="mt-6 text-sm text-primary underline-offset-4 hover:underline">
        {t.common.backToSignIn}
      </Link>
    </AuthLayout>
  );
}
