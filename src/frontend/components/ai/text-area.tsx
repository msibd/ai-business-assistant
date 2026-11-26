"use client";

import { useId, type ComponentProps } from "react";
import { Label } from "@/components/ui/label";

/** Labeled textarea with hint and a live character count (owner-written AI texts have length limits). */
export function TextArea({
  label,
  hint,
  value,
  maxLength,
  ...props
}: { label: string; hint?: string; value: string; maxLength: number } & Omit<ComponentProps<"textarea">, "value" | "maxLength">) {
  const id = useId();
  return (
    <div className="grid gap-1.5">
      <Label htmlFor={id}>{label}</Label>
      <textarea
        id={id}
        value={value}
        maxLength={maxLength}
        aria-describedby={hint ? `${id}-hint` : undefined}
        className="min-h-20 w-full resize-y rounded-lg border border-input bg-card px-3 py-2 text-base outline-none focus-visible:border-ring focus-visible:ring-3 focus-visible:ring-ring/40"
        {...props}
      />
      <div className="flex justify-between gap-2 text-sm text-muted-foreground">
        <span id={hint ? `${id}-hint` : undefined}>{hint}</span>
        <span className="shrink-0 tabular-nums">
          {value.length}/{maxLength}
        </span>
      </div>
    </div>
  );
}
