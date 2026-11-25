"use client";

import { useState, type FormEvent } from "react";
import Link from "next/link";
import { AuthLayout } from "@/components/auth-layout";
import { Field, FormMessage } from "@/components/form";
import { Button } from "@/components/ui/button";
import { api } from "@/lib/api";
import { useI18n } from "@/lib/i18n";

export default function ForgotPasswordPage() {
  const { t, errorMessage } = useI18n();
  const [email, setEmail] = useState("");
  const [error, setError] = useState<unknown>(null);
  const [sent, setSent] = useState(false);
  const [busy, setBusy] = useState(false);

  async function onSubmit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await api.forgotPassword(email);
      setSent(true);
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  }

  return (
    <AuthLayout title={t.forgot.title}>
      {sent ? (
        <FormMessage tone="success">{t.forgot.sent}</FormMessage>
      ) : (
        <form onSubmit={onSubmit} className="grid gap-4" noValidate>
          <p className="text-muted-foreground">{t.forgot.hint}</p>
          <Field label={t.common.email} type="email" autoComplete="email" required value={email} onChange={(e) => setEmail(e.target.value)} />
          <FormMessage>{error ? errorMessage(error) : null}</FormMessage>
          <Button type="submit" size="lg" className="h-10 text-base" disabled={busy}>
            {t.forgot.submit}
          </Button>
        </form>
      )}
      <Link href="/login" className="mt-6 text-sm text-primary underline-offset-4 hover:underline">
        {t.common.backToSignIn}
      </Link>
    </AuthLayout>
  );
}
