"use client";

import { useState, type FormEvent } from "react";
import { Field, FormMessage } from "@/components/form";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { ApiError } from "@/lib/api";
import { useI18n } from "@/lib/i18n";

export type FieldSpec = {
  name: string;
  label: string;
  placeholder?: string;
  hint?: string;
  required?: boolean;
  maxLength?: number;
  inputMode?: "text" | "numeric" | "tel" | "url" | "decimal";
};

/**
 * Small create/edit form in a dialog for simple records (chambers, doctors, services).
 * Values are strings; the caller converts them. Server field errors appear under the matching input.
 */
export function FormDialog({
  open,
  title,
  fields,
  initial,
  submitLabel,
  onClose,
  onSubmit,
}: {
  open: boolean;
  title: string;
  fields: FieldSpec[];
  initial: Record<string, string>;
  submitLabel: string;
  onClose: () => void;
  onSubmit: (values: Record<string, string>) => Promise<void>;
}) {
  const { t, errorMessage } = useI18n();
  const [values, setValues] = useState<Record<string, string>>(initial);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await onSubmit(values);
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  }

  return (
    <Dialog open={open} onOpenChange={(next) => !next && onClose()}>
      <DialogContent className="max-h-[90dvh] overflow-y-auto">
        <form onSubmit={submit} className="grid gap-4" noValidate>
          <DialogHeader>
            <DialogTitle>{title}</DialogTitle>
          </DialogHeader>
          {fields.map((f) => (
            <Field
              key={f.name}
              label={f.required ? f.label : `${f.label} (${t.clinic.common.optional})`}
              placeholder={f.placeholder}
              hint={f.hint}
              required={f.required}
              maxLength={f.maxLength}
              inputMode={f.inputMode}
              value={values[f.name] ?? ""}
              onChange={(e) => setValues({ ...values, [f.name]: e.target.value })}
              error={error instanceof ApiError ? error.fieldError(f.name) : undefined}
            />
          ))}
          <FormMessage>{error ? errorMessage(error) : null}</FormMessage>
          <DialogFooter>
            <Button type="button" variant="outline" onClick={onClose}>
              {t.clinic.common.cancel}
            </Button>
            <Button type="submit" disabled={busy}>
              {submitLabel}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  );
}
