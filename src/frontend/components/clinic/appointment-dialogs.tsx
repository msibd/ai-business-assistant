"use client";

import { useEffect, useState, type FormEvent } from "react";
import { toast } from "sonner";
import { Field, FormMessage } from "@/components/form";
import { NativeSelect } from "@/components/native-select";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { ApiError, clinicApi, type Appointment, type Service, type Session, type VisitType } from "@/lib/api";
import { numberOrNull } from "@/lib/clinic";
import { format, formatMoney, formatNumber, formatTime, useI18n } from "@/lib/i18n";

const VISIT_TYPES: VisitType[] = ["new", "follow_up", "report"];

function sessionLabel(locale: "bn" | "en", s: Session, freeLabel: string): string {
  return `${s.doctorName}, ${s.locationName}, ${formatTime(locale, s.startTime)}–${formatTime(locale, s.endTime)} (${freeLabel})`;
}

/** Gives a new serial in one of the day's open sessions. The submit button is disabled while sending (no double booking). */
export function BookingDialog({
  open,
  onOpenChange,
  orgId,
  sessions,
  services,
  isToday,
  defaultSessionId,
  onBooked,
}: {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  orgId: string;
  sessions: Session[];
  services: Service[];
  isToday: boolean;
  defaultSessionId?: string;
  onBooked: () => Promise<void>;
}) {
  const { t, locale, errorMessage } = useI18n();
  const c = t.clinic;
  const bookable = sessions.filter((s) => s.status === "open" && s.free > 0);

  const [sessionId, setSessionId] = useState("");
  const [name, setName] = useState("");
  const [phone, setPhone] = useState("");
  const [age, setAge] = useState("");
  const [visitType, setVisitType] = useState<VisitType>("new");
  const [serviceId, setServiceId] = useState("");
  const [walkIn, setWalkIn] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  const chosen = bookable.find((s) => s.id === sessionId) ?? bookable.find((s) => s.id === defaultSessionId) ?? bookable[0];
  const fee = chosen ? { new: chosen.feeNew, follow_up: chosen.feeFollowUp, report: chosen.feeReport }[visitType] : null;

  function reset() {
    setSessionId("");
    setName("");
    setPhone("");
    setAge("");
    setVisitType("new");
    setServiceId("");
    setWalkIn(false);
    setError(null);
  }

  async function onSubmit(event: FormEvent) {
    event.preventDefault();
    if (!chosen || busy) return;
    setBusy(true);
    setError(null);
    try {
      const appointment = await clinicApi.book(orgId, {
        sessionId: chosen.id,
        patientName: name,
        patientPhone: phone,
        patientAge: numberOrNull(age),
        visitType,
        serviceId: serviceId || null,
        walkIn: isToday && walkIn,
      });
      toast.success(
        format(c.booking.done, { serial: formatNumber(locale, appointment.serialNo), code: appointment.bookingCode }),
        { duration: 10000 },
      );
      reset();
      onOpenChange(false);
      await onBooked();
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  }

  const fieldError = (f: string) => (error instanceof ApiError ? error.fieldError(f) : undefined);

  return (
    <Dialog
      open={open}
      onOpenChange={(next) => {
        if (!next) reset();
        onOpenChange(next);
      }}
    >
      <DialogContent className="max-h-[90dvh] overflow-y-auto">
        <form onSubmit={onSubmit} className="grid gap-4" noValidate>
          <DialogHeader>
            <DialogTitle>{c.booking.title}</DialogTitle>
          </DialogHeader>
          {bookable.length === 0 ? (
            <FormMessage>{c.booking.noOpenSessions}</FormMessage>
          ) : (
            <>
              <NativeSelect label={c.booking.session} value={chosen?.id ?? ""} onChange={(e) => setSessionId(e.target.value)}>
                {bookable.map((s) => (
                  <option key={s.id} value={s.id}>
                    {sessionLabel(locale, s, format(c.queue.seats, { free: formatNumber(locale, s.free), capacity: formatNumber(locale, s.capacity) }))}
                  </option>
                ))}
              </NativeSelect>
              <Field label={c.booking.patientName} required maxLength={200} value={name} onChange={(e) => setName(e.target.value)} error={fieldError("patientName")} />
              <Field
                label={c.booking.patientPhone}
                hint={c.booking.phoneHint}
                inputMode="tel"
                autoComplete="off"
                required
                value={phone}
                onChange={(e) => setPhone(e.target.value)}
                error={fieldError("patientPhone")}
              />
              <div className="grid grid-cols-[6rem_1fr] gap-3">
                <Field label={c.booking.patientAge} inputMode="numeric" maxLength={3} value={age} onChange={(e) => setAge(e.target.value)} error={fieldError("patientAge")} />
                <NativeSelect label={c.booking.visitType} value={visitType} onChange={(e) => setVisitType(e.target.value as VisitType)}>
                  {VISIT_TYPES.map((v) => (
                    <option key={v} value={v}>
                      {c.visitTypes[v]}
                    </option>
                  ))}
                </NativeSelect>
              </div>
              {services.length > 0 && (
                <NativeSelect label={`${c.booking.service} (${c.common.optional})`} value={serviceId} onChange={(e) => setServiceId(e.target.value)}>
                  <option value="">{c.common.none}</option>
                  {services.map((s) => (
                    <option key={s.id} value={s.id}>
                      {s.name}
                    </option>
                  ))}
                </NativeSelect>
              )}
              {isToday && (
                <label className="flex items-center gap-2 text-sm">
                  <input type="checkbox" className="size-4 accent-primary" checked={walkIn} onChange={(e) => setWalkIn(e.target.checked)} />
                  {c.booking.walkIn}
                </label>
              )}
              {fee != null && (
                <p className="text-sm text-muted-foreground">
                  {c.booking.fee}: <span className="font-medium text-foreground">{formatMoney(locale, fee)}</span>
                </p>
              )}
            </>
          )}
          <FormMessage>{error ? errorMessage(error) : null}</FormMessage>
          <DialogFooter>
            <Button type="button" variant="outline" onClick={() => onOpenChange(false)}>
              {c.common.cancel}
            </Button>
            <Button type="submit" disabled={busy || !chosen}>
              {c.booking.submit}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  );
}

export function CancelDialog({
  appointment,
  orgId,
  onClose,
  onDone,
}: {
  appointment: Appointment | null;
  orgId: string;
  onClose: () => void;
  onDone: () => Promise<void>;
}) {
  const { t, locale, errorMessage } = useI18n();
  const c = t.clinic;
  const [reason, setReason] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);

  async function confirm() {
    if (!appointment) return;
    setBusy(true);
    setError(null);
    try {
      await clinicApi.cancel(orgId, appointment.id, reason.trim() || null);
      toast.success(c.cancelDialog.done);
      setReason("");
      onClose();
      await onDone();
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  }

  return (
    <Dialog open={appointment !== null} onOpenChange={(open) => !open && onClose()}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{c.cancelDialog.title}</DialogTitle>
          <DialogDescription>
            {appointment &&
              format(c.cancelDialog.body, { name: appointment.patientName, serial: formatNumber(locale, appointment.serialNo) })}
          </DialogDescription>
        </DialogHeader>
        <Field label={`${c.cancelDialog.reason} (${c.common.optional})`} maxLength={300} value={reason} onChange={(e) => setReason(e.target.value)} />
        <FormMessage>{error ? errorMessage(error) : null}</FormMessage>
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>
            {c.common.close}
          </Button>
          <Button variant="destructive" onClick={confirm} disabled={busy}>
            {c.cancelDialog.confirm}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}

export function RescheduleDialog({
  appointment,
  orgId,
  minDate,
  onClose,
  onDone,
}: {
  appointment: Appointment | null;
  orgId: string;
  minDate: string;
  onClose: () => void;
  onDone: () => Promise<void>;
}) {
  const { t, locale, errorMessage } = useI18n();
  const c = t.clinic;
  const [date, setDate] = useState("");
  const [sessions, setSessions] = useState<Session[]>([]);
  const [sessionId, setSessionId] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);

  const day = date || appointment?.date || minDate;

  useEffect(() => {
    if (!appointment) return;
    let cancelled = false;
    clinicApi.sessions(orgId, day).then(
      (list) => !cancelled && setSessions(list),
      (err) => !cancelled && setError(err),
    );
    return () => {
      cancelled = true;
    };
  }, [appointment, orgId, day]);

  const options = sessions.filter((s) => s.id !== appointment?.sessionId && s.status === "open" && s.free > 0);
  const chosen = options.find((s) => s.id === sessionId) ?? options[0];

  function close() {
    setDate("");
    setSessionId("");
    setError(null);
    onClose();
  }

  async function confirm() {
    if (!appointment || !chosen) return;
    setBusy(true);
    setError(null);
    try {
      const moved = await clinicApi.reschedule(orgId, appointment.id, chosen.id);
      toast.success(format(c.rescheduleDialog.done, { serial: formatNumber(locale, moved.serialNo) }));
      close();
      await onDone();
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  }

  return (
    <Dialog open={appointment !== null} onOpenChange={(open) => !open && close()}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{c.rescheduleDialog.title}</DialogTitle>
          <DialogDescription>{appointment?.patientName}</DialogDescription>
        </DialogHeader>
        <Field label={c.rescheduleDialog.date} type="date" min={minDate} value={day} onChange={(e) => setDate(e.target.value)} />
        {options.length === 0 ? (
          <FormMessage>{c.booking.noOpenSessions}</FormMessage>
        ) : (
          <NativeSelect label={c.booking.session} value={chosen?.id ?? ""} onChange={(e) => setSessionId(e.target.value)}>
            {options.map((s) => (
              <option key={s.id} value={s.id}>
                {sessionLabel(locale, s, format(c.queue.seats, { free: formatNumber(locale, s.free), capacity: formatNumber(locale, s.capacity) }))}
              </option>
            ))}
          </NativeSelect>
        )}
        <FormMessage>{error ? errorMessage(error) : null}</FormMessage>
        <DialogFooter>
          <Button variant="outline" onClick={close}>
            {c.common.close}
          </Button>
          <Button onClick={confirm} disabled={busy || !chosen}>
            {c.rescheduleDialog.confirm}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}
