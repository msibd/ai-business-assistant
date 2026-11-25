"use client";

import { useState, type FormEvent } from "react";
import { useRouter } from "next/navigation";
import { AuthLayout } from "@/components/auth-layout";
import { Field, FormMessage } from "@/components/form";
import { Button } from "@/components/ui/button";
import { api, ApiError } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { Loading, useRequireAuth } from "@/lib/guards";
import { useI18n } from "@/lib/i18n";

export default function OnboardingPage() {
  const { t, locale, errorMessage } = useI18n();
  const me = useRequireAuth();
  const { refresh } = useAuth();
  const router = useRouter();
  const [name, setName] = useState("");
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  async function onSubmit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const organization = await api.createOrganization({ name, locale });
      await refresh();
      router.replace(`/o/${organization.slug}`);
    } catch (err) {
      setError(err);
      setBusy(false);
    }
  }

  if (!me) return <Loading />;

  return (
    <AuthLayout title={t.onboarding.title}>
      <form onSubmit={onSubmit} className="grid gap-4" noValidate>
        <Field
          label={t.onboarding.name}
          placeholder={t.onboarding.namePlaceholder}
          hint={t.onboarding.hint}
          required
          maxLength={200}
          value={name}
          onChange={(e) => setName(e.target.value)}
          error={error instanceof ApiError ? error.fieldError("name") : undefined}
        />
        <FormMessage>{error ? errorMessage(error) : null}</FormMessage>
        <Button type="submit" size="lg" className="h-10 text-base" disabled={busy}>
          {t.onboarding.submit}
        </Button>
      </form>
    </AuthLayout>
  );
}
