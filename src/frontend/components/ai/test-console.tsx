"use client";

import { useRef, useState, type FormEvent } from "react";
import { RotateCcw, Send } from "lucide-react";
import { FormMessage } from "@/components/form";
import { Button } from "@/components/ui/button";
import { aiApi, type AiTestLine, type AiTestResult } from "@/lib/api";
import { format, useI18n } from "@/lib/i18n";
import { cn } from "@/lib/utils";

type Line = AiTestLine & { result?: AiTestResult };

/**
 * "Try the AI": the owner chats as a patient. Same engine and safety checks as Messenger, real clinic data,
 * but the API never books, never edits customers and never sends anything.
 */
export function AiTestConsole({ orgId, onUsed }: { orgId: string; onUsed: () => void }) {
  const { t, errorMessage } = useI18n();
  const c = t.ai.test;
  const [lines, setLines] = useState<Line[]>([]);
  const [text, setText] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const bottom = useRef<HTMLDivElement>(null);

  const send = async (e: FormEvent) => {
    e.preventDefault();
    const body = text.trim();
    if (!body || busy) return;
    const next: Line[] = [...lines, { role: "customer", text: body }];
    setLines(next);
    setText("");
    setBusy(true);
    setError(null);
    try {
      const result = await aiApi.test(orgId, next.map(({ role, text: t2 }) => ({ role, text: t2 })));
      setLines([...next, { role: "assistant", text: result.reply, result }]);
      onUsed();
    } catch (err) {
      setError(err);
      setLines(lines); // let the owner retry the same text
      setText(body);
    } finally {
      setBusy(false);
      requestAnimationFrame(() => bottom.current?.scrollIntoView({ block: "end" }));
    }
  };

  return (
    <section className="space-y-3 rounded-xl border border-border bg-card p-4" aria-labelledby="ai-test-title">
      <div className="flex items-start justify-between gap-2">
        <div>
          <h2 id="ai-test-title" className="text-lg font-semibold">{c.title}</h2>
          <p className="text-sm text-muted-foreground">{c.hint}</p>
        </div>
        {lines.length > 0 && (
          <Button variant="ghost" size="sm" onClick={() => setLines([])}>
            <RotateCcw />
            {c.reset}
          </Button>
        )}
      </div>

      <ol className="max-h-96 space-y-2 overflow-y-auto" aria-live="polite">
        {lines.map((l, i) => (
          <li key={i} className={cn("flex", l.role === "customer" ? "justify-end" : "justify-start")}>
            <div
              className={cn(
                "max-w-[85%] rounded-2xl px-3.5 py-2",
                l.role === "customer" ? "rounded-br-sm bg-muted" : "rounded-bl-sm bg-primary text-primary-foreground",
              )}
            >
              <p className="text-xs opacity-75">{l.role === "customer" ? c.you : c.ai}</p>
              <p className="whitespace-pre-wrap break-words">{l.text}</p>
              {l.result && (
                <p className="mt-1 text-xs opacity-80">
                  {l.result.handoffReason && (
                    <span className="mr-1 rounded bg-marigold px-1 text-foreground">
                      {format(c.handoff, { reason: t.ai.reasons[l.result.handoffReason] ?? l.result.handoffReason })}
                    </span>
                  )}
                  {format(c.meta, { tools: String(l.result.toolCalls), cost: l.result.estimatedCostUsd.toFixed(4) })}
                </p>
              )}
            </div>
          </li>
        ))}
        {busy && <li className="text-sm text-muted-foreground">{c.thinking}</li>}
        <div ref={bottom} />
      </ol>

      {error ? <FormMessage>{errorMessage(error)}</FormMessage> : null}

      <form onSubmit={send} className="flex gap-2">
        <label htmlFor="ai-test-input" className="sr-only">{c.placeholder}</label>
        <input
          id="ai-test-input"
          value={text}
          onChange={(e) => setText(e.target.value)}
          maxLength={2000}
          placeholder={c.placeholder}
          className="h-10 min-w-0 flex-1 rounded-lg border border-input bg-background px-3 text-base outline-none focus-visible:ring-2 focus-visible:ring-ring"
        />
        <Button type="submit" disabled={busy || !text.trim()}>
          <Send />
          {c.send}
        </Button>
      </form>
    </section>
  );
}
