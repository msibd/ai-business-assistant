"use client";

import { useCallback, useEffect, useState, type FormEvent } from "react";
import { Plus, Trash2 } from "lucide-react";
import { toast } from "sonner";
import { AiTestConsole } from "@/components/ai/test-console";
import { TextArea } from "@/components/ai/text-area";
import { Field, FormMessage } from "@/components/form";
import { NativeSelect } from "@/components/native-select";
import { Button } from "@/components/ui/button";
import { aiApi, type AiAgent, type AiAgentSettings, type AiUsage, type BusinessHours } from "@/lib/api";
import { format, formatNumber, useI18n } from "@/lib/i18n";
import { hasRole, useOrg } from "@/lib/org";

const toSettings = (a: AiAgent): AiAgentSettings => ({
  name: a.name,
  isEnabled: a.isEnabled,
  tone: a.tone,
  languageMode: a.languageMode,
  customInstructions: a.customInstructions,
  greetingMessage: a.greetingMessage,
  clinicInfo: a.clinicInfo,
  handoffKeywords: a.handoffKeywords,
  businessHours: a.businessHours,
  outsideHoursBehavior: a.outsideHoursBehavior,
  modelTier: a.modelTier,
  bookingMode: a.bookingMode,
});

/** Owner/admin page: AI assistant settings, this month's usage and the "try the AI" console. */
export default function AiSettingsPage() {
  const { t, locale, errorMessage } = useI18n();
  const a = t.ai;
  const org = useOrg();
  const orgId = org.organizationId;

  const [agent, setAgent] = useState<AiAgent | null>(null);
  const [form, setForm] = useState<AiAgentSettings | null>(null);
  const [keywords, setKeywords] = useState("");
  const [usage, setUsage] = useState<AiUsage | null>(null);
  const [loadError, setLoadError] = useState<unknown>(null);
  const [saving, setSaving] = useState(false);
  const [saveError, setSaveError] = useState<unknown>(null);

  const loadUsage = useCallback(() => {
    aiApi.usage(orgId).then(setUsage, () => undefined);
  }, [orgId]);

  useEffect(() => {
    let cancelled = false;
    Promise.all([aiApi.agent(orgId), aiApi.usage(orgId)]).then(
      ([ag, us]) => {
        if (cancelled) return;
        setAgent(ag);
        setForm(toSettings(ag));
        setKeywords(ag.handoffKeywords.join(", "));
        setUsage(us);
      },
      (err) => !cancelled && setLoadError(err),
    );
    return () => {
      cancelled = true;
    };
  }, [orgId]);

  if (!hasRole(org.role, "admin")) return <FormMessage>{t.errors.forbidden}</FormMessage>;
  if (loadError) return <FormMessage>{errorMessage(loadError)}</FormMessage>;
  if (!form || !agent) return null;

  const set = <K extends keyof AiAgentSettings>(key: K, value: AiAgentSettings[K]) => setForm({ ...form, [key]: value });
  const setHours = (i: number, patch: Partial<BusinessHours>) =>
    set("businessHours", form.businessHours.map((h, j) => (j === i ? { ...h, ...patch } : h)));

  const save = async (e: FormEvent) => {
    e.preventDefault();
    setSaving(true);
    setSaveError(null);
    try {
      const saved = await aiApi.saveAgent(orgId, {
        ...form,
        name: form.name.trim(),
        customInstructions: form.customInstructions?.trim() || null,
        greetingMessage: form.greetingMessage?.trim() || null,
        clinicInfo: form.clinicInfo?.trim() || null,
        handoffKeywords: keywords.split(",").map((k) => k.trim()).filter(Boolean),
      });
      setAgent(saved);
      setForm(toSettings(saved));
      toast.success(a.saved);
    } catch (err) {
      setSaveError(err);
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="space-y-6">
      <header className="space-y-2">
        <h1 className="text-2xl font-semibold">{a.title}</h1>
        <p className="max-w-prose text-muted-foreground">{a.intro}</p>
        {!agent.aiAvailable && <FormMessage>{a.notConfigured}</FormMessage>}
      </header>

      {usage && (
        <section className="flex flex-wrap gap-x-6 gap-y-1 rounded-xl border border-border bg-card p-4 text-sm" aria-label={a.usage.title}>
          <span className="font-medium">{a.usage.title}</span>
          <span>{format(a.usage.replies, { used: formatNumber(locale, usage.replies), limit: formatNumber(locale, usage.replyLimit) })}</span>
          <span>{format(a.usage.tests, { used: formatNumber(locale, usage.testMessages), limit: formatNumber(locale, usage.testLimit) })}</span>
          <span>{format(a.usage.cost, { cost: usage.estimatedCostUsd.toFixed(2) })}</span>
        </section>
      )}

      <form onSubmit={save} className="space-y-6">
        <label className="flex items-start gap-3 rounded-xl border border-border bg-card p-4">
          <input type="checkbox" className="mt-1 size-5" checked={form.isEnabled} onChange={(e) => set("isEnabled", e.target.checked)} />
          <span>
            <span className="block font-semibold">{a.enabled}</span>
            <span className="block text-sm text-muted-foreground">{a.enabledHint}</span>
          </span>
        </label>

        <fieldset className="grid gap-4 rounded-xl border border-border bg-card p-4 sm:grid-cols-2">
          <legend className="px-1 font-semibold">{a.sections.persona}</legend>
          <Field label={a.name} value={form.name} maxLength={60} required onChange={(e) => set("name", e.target.value)} />
          <NativeSelect label={a.tone} value={form.tone} onChange={(e) => set("tone", e.target.value as AiAgentSettings["tone"])}>
            {(["friendly", "formal"] as const).map((v) => <option key={v} value={v}>{a.tones[v]}</option>)}
          </NativeSelect>
          <NativeSelect label={a.language} value={form.languageMode}
            onChange={(e) => set("languageMode", e.target.value as AiAgentSettings["languageMode"])}>
            {(["auto", "bn", "en"] as const).map((v) => <option key={v} value={v}>{a.languages[v]}</option>)}
          </NativeSelect>
          <NativeSelect label={a.modelTier} value={form.modelTier}
            onChange={(e) => set("modelTier", e.target.value as AiAgentSettings["modelTier"])}>
            {(["standard", "advanced"] as const).map((v) => <option key={v} value={v}>{a.modelTiers[v]}</option>)}
          </NativeSelect>
          <div className="sm:col-span-2">
            <TextArea label={a.greeting} value={form.greetingMessage ?? ""} maxLength={500} rows={2}
              onChange={(e) => set("greetingMessage", e.target.value)} />
          </div>
        </fieldset>

        <fieldset className="grid gap-4 rounded-xl border border-border bg-card p-4">
          <legend className="px-1 font-semibold">{a.sections.knowledge}</legend>
          <TextArea label={a.clinicInfo} hint={a.clinicInfoHint} value={form.clinicInfo ?? ""} maxLength={4000} rows={4}
            onChange={(e) => set("clinicInfo", e.target.value)} />
          <TextArea label={a.instructions} hint={a.instructionsHint} value={form.customInstructions ?? ""} maxLength={2000} rows={3}
            onChange={(e) => set("customInstructions", e.target.value)} />
        </fieldset>

        <fieldset className="grid gap-4 rounded-xl border border-border bg-card p-4 sm:grid-cols-2">
          <legend className="px-1 font-semibold">{a.sections.rules}</legend>
          <NativeSelect label={a.bookingMode} value={form.bookingMode}
            onChange={(e) => set("bookingMode", e.target.value as AiAgentSettings["bookingMode"])}>
            {(["instant", "request"] as const).map((v) => <option key={v} value={v}>{a.bookingModes[v]}</option>)}
          </NativeSelect>
          <Field label={a.keywords} value={keywords} onChange={(e) => setKeywords(e.target.value)} />
        </fieldset>

        <fieldset className="space-y-3 rounded-xl border border-border bg-card p-4">
          <legend className="px-1 font-semibold">{a.sections.hours}</legend>
          <p className="text-sm text-muted-foreground">{a.hoursHint}</p>
          <ul className="space-y-2">
            {form.businessHours.map((h, i) => (
              <li key={i} className="flex flex-wrap items-end gap-2">
                <NativeSelect aria-label={a.sections.hours} value={h.weekday} onChange={(e) => setHours(i, { weekday: Number(e.target.value) })}>
                  {a.weekdays.map((d, n) => <option key={n} value={n}>{d}</option>)}
                </NativeSelect>
                <input type="time" aria-label="start" value={h.start} onChange={(e) => setHours(i, { start: e.target.value })}
                  className="h-10 rounded-lg border border-input bg-card px-2" />
                <span aria-hidden>–</span>
                <input type="time" aria-label="end" value={h.end} onChange={(e) => setHours(i, { end: e.target.value })}
                  className="h-10 rounded-lg border border-input bg-card px-2" />
                <Button type="button" variant="ghost" size="sm" onClick={() => set("businessHours", form.businessHours.filter((_, j) => j !== i))}>
                  <Trash2 />
                  {a.remove}
                </Button>
              </li>
            ))}
          </ul>
          <Button type="button" variant="outline" size="sm"
            onClick={() => set("businessHours", [...form.businessHours, { weekday: 6, start: "17:00", end: "21:00" }])}>
            <Plus />
            {a.addWindow}
          </Button>
          <NativeSelect label={a.outside} value={form.outsideHoursBehavior}
            onChange={(e) => set("outsideHoursBehavior", e.target.value as AiAgentSettings["outsideHoursBehavior"])}>
            {(["reply_normally", "reply_and_inform_closed", "handoff_only"] as const).map((v) => (
              <option key={v} value={v}>{a.outsideModes[v]}</option>
            ))}
          </NativeSelect>
        </fieldset>

        {saveError ? <FormMessage>{errorMessage(saveError)}</FormMessage> : null}
        <Button type="submit" size="lg" disabled={saving}>{a.save}</Button>
      </form>

      <AiTestConsole orgId={orgId} onUsed={loadUsage} />
    </div>
  );
}
