"use client";

import { useEffect, useState, type FormEvent } from "react";
import { toast } from "sonner";
import { Field, FormMessage } from "@/components/form";
import { NativeSelect } from "@/components/native-select";
import { Button } from "@/components/ui/button";
import { api, ApiError, type Organization } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useI18n } from "@/lib/i18n";
import { hasRole, useOrg } from "@/lib/org";

// Time zones a Bangladeshi clinic is likely to need; the API accepts any IANA zone.
const TIMEZONES = ["Asia/Dhaka", "Asia/Kolkata", "Asia/Dubai", "Asia/Riyadh", "Asia/Singapore", "Europe/London", "UTC"];

export default function SettingsPage() {
  const { t, errorMessage } = useI18n();
  const org = useOrg();
  const { refresh } = useAuth();
  const canEdit = hasRole(org.role, "admin");

  const [loaded, setLoaded] = useState<Organization | null>(null);
  const [name, setName] = useState("");
  const [timezone, setTimezone] = useState("Asia/Dhaka");
  const [orgLocale, setOrgLocale] = useState<"bn" | "en">("bn");
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    let cancelled = false;
    api.getOrganization(org.organizationId).then(
      (o) => {
        if (cancelled) return;
        setLoaded(o);
        setName(o.name);
        setTimezone(o.timezone);
        setOrgLocale(o.locale);
      },
      (err) => !cancelled && setError(err),
    );
    return () => {
      cancelled = true;
    };
  }, [org.organizationId]);

  async function onSubmit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const updated = await api.updateOrganization(org.organizationId, { name, timezone, locale: orgLocale });
      setLoaded(updated);
      await refresh(); // the name is shown in the sidebar
      toast.success(t.common.saved);
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  }

  return (
    <section className="max-w-lg">
      <h1 className="mb-6 text-2xl font-semibold tracking-tight">{t.settings.title}</h1>
      {!loaded && !error && <p className="text-muted-foreground">{t.common.loading}</p>}
      {loaded && (
        <form onSubmit={onSubmit} className="grid gap-5" noValidate>
          {!canEdit && <FormMessage tone="success">{t.settings.readOnly}</FormMessage>}
          <Field
            label={t.settings.name}
            required
            maxLength={200}
            disabled={!canEdit}
            value={name}
            onChange={(e) => setName(e.target.value)}
            error={error instanceof ApiError ? error.fieldError("name") : undefined}
          />
          <NativeSelect label={t.settings.timezone} value={timezone} disabled={!canEdit} onChange={(e) => setTimezone(e.target.value)}>
            {[...new Set([timezone, ...TIMEZONES])].map((tz) => (
              <option key={tz} value={tz}>
                {tz}
              </option>
            ))}
          </NativeSelect>
          <NativeSelect
            label={t.settings.locale}
            value={orgLocale}
            disabled={!canEdit}
            onChange={(e) => setOrgLocale(e.target.value === "en" ? "en" : "bn")}
          >
            <option value="bn">বাংলা</option>
            <option value="en">English</option>
          </NativeSelect>
          <FormMessage>{error ? errorMessage(error) : null}</FormMessage>
          {canEdit && (
            <Button type="submit" size="lg" className="h-10 justify-self-start px-5 text-base" disabled={busy}>
              {t.common.save}
            </Button>
          )}
        </form>
      )}
      {!loaded && error ? <FormMessage>{errorMessage(error)}</FormMessage> : null}
    </section>
  );
}
