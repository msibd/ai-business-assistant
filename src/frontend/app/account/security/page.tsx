"use client";

import { useState, type FormEvent } from "react";
import Link from "next/link";
import QRCode from "qrcode";
import { toast } from "sonner";
import { Field, FormMessage } from "@/components/form";
import { Button } from "@/components/ui/button";
import { api } from "@/lib/api";
import { homePathFor, useAuth } from "@/lib/auth";
import { Loading, useRequireAuth } from "@/lib/guards";
import { useI18n } from "@/lib/i18n";

type Setup = { sharedKey: string; authenticatorUri: string; qr: string };

export default function SecurityPage() {
  const { t, errorMessage } = useI18n();
  const me = useRequireAuth();
  const { refresh } = useAuth();
  const [setup, setSetup] = useState<Setup | null>(null);
  const [recoveryCodes, setRecoveryCodes] = useState<string[] | null>(null);
  const [code, setCode] = useState("");
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  if (!me) return <Loading />;

  async function start() {
    setError(null);
    try {
      const result = await api.twoFactorSetup();
      // The QR code is drawn in the browser; the secret never goes to a third-party service.
      const qr = await QRCode.toDataURL(result.authenticatorUri, { margin: 1, width: 220 });
      setCode("");
      setSetup({ ...result, qr });
    } catch (err) {
      setError(err);
    }
  }

  async function enable(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const result = await api.twoFactorEnable(code.trim());
      setRecoveryCodes(result.recoveryCodes);
      setSetup(null);
      await refresh();
      toast.success(t.security.enabled);
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  }

  async function disable(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await api.twoFactorDisable(code.trim());
      setCode("");
      await refresh();
      toast.success(t.security.disabled);
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  }

  return (
    <main className="mx-auto max-w-xl px-6 py-10">
      <Link href={homePathFor(me)} className="text-sm text-primary underline-offset-4 hover:underline">
        {t.shell.home}
      </Link>
      <h1 className="mt-4 mb-8 text-2xl font-semibold tracking-tight">{t.security.title}</h1>

      <section className="rounded-lg border bg-card p-6">
        <div className="flex items-center justify-between gap-4">
          <h2 className="text-lg font-semibold">{t.security.twoFactor}</h2>
          <span className={me.twoFactorEnabled ? "font-medium text-primary" : "text-muted-foreground"}>
            {me.twoFactorEnabled ? t.security.on : t.security.off}
          </span>
        </div>

        {recoveryCodes && (
          <div className="mt-6 grid gap-3">
            <h3 className="font-semibold">{t.security.recoveryTitle}</h3>
            <p className="text-sm text-muted-foreground">{t.security.recoveryBody}</p>
            <ul className="grid grid-cols-2 gap-2 rounded-md border bg-muted p-4 font-mono text-sm" aria-label={t.security.recoveryTitle}>
              {recoveryCodes.map((c) => (
                <li key={c}>{c}</li>
              ))}
            </ul>
            <Button variant="outline" className="justify-self-start" onClick={() => setRecoveryCodes(null)}>
              {t.security.recoveryDone}
            </Button>
          </div>
        )}

        {!me.twoFactorEnabled && !setup && !recoveryCodes && (
          <div className="mt-4 grid gap-4">
            <p className="text-muted-foreground">{t.security.why}</p>
            <Button size="lg" className="h-10 justify-self-start px-5 text-base" onClick={start}>
              {t.security.start}
            </Button>
          </div>
        )}

        {setup && (
          <form onSubmit={enable} className="mt-6 grid gap-4" noValidate>
            <p>{t.security.scan}</p>
            {/* eslint-disable-next-line @next/next/no-img-element -- data: URL generated locally */}
            <img src={setup.qr} alt="" width={220} height={220} className="rounded-md border bg-white p-2" />
            <div className="text-sm">
              <p className="text-muted-foreground">{t.security.manual}</p>
              <code className="mt-1 block break-all rounded bg-muted px-2 py-1">{setup.sharedKey}</code>
            </div>
            <Field
              label={t.security.confirm}
              inputMode="numeric"
              autoComplete="one-time-code"
              maxLength={6}
              required
              value={code}
              onChange={(e) => setCode(e.target.value)}
            />
            <Button type="submit" size="lg" className="h-10 justify-self-start px-5 text-base" disabled={busy}>
              {t.security.enable}
            </Button>
          </form>
        )}

        {me.twoFactorEnabled && !recoveryCodes && (
          <form onSubmit={disable} className="mt-6 grid gap-4" noValidate>
            <Field
              label={t.twoFactor.code}
              hint={t.security.disableHint}
              inputMode="numeric"
              autoComplete="one-time-code"
              maxLength={6}
              required
              value={code}
              onChange={(e) => setCode(e.target.value)}
            />
            <Button type="submit" variant="destructive" className="justify-self-start" disabled={busy}>
              {t.security.disable}
            </Button>
          </form>
        )}

        <div className="mt-4">
          <FormMessage>{error ? errorMessage(error) : null}</FormMessage>
        </div>
      </section>
    </main>
  );
}
