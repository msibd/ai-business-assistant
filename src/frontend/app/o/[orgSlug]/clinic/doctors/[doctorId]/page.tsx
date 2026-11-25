"use client";

import { useCallback, useEffect, useState, type FormEvent } from "react";
import Link from "next/link";
import { useParams } from "next/navigation";
import { toast } from "sonner";
import { Field, FormMessage } from "@/components/form";
import { NativeSelect } from "@/components/native-select";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { ApiError, clinicApi, type Doctor, type Location, type Schedule, type ScheduleChange, type ScheduleInput } from "@/lib/api";
import { numberOrNull, useClinicToday } from "@/lib/clinic";
import { format, formatMoney, formatNumber, formatTime, useI18n } from "@/lib/i18n";
import { hasRole, useOrg } from "@/lib/org";

type Data = { doctor: Doctor | null; locations: Location[]; schedules: Schedule[] };

/** One doctor's weekly schedule: which day, which chamber, hours, maximum serials and fees. */
export default function DoctorSchedulePage() {
  const { t, locale, errorMessage } = useI18n();
  const c = t.clinic;
  const org = useOrg();
  const { doctorId } = useParams<{ doctorId: string }>();
  const canEdit = hasRole(org.role, "admin");
  const today = useClinicToday(org.organizationId);
  const [data, setData] = useState<Data | null>(null);
  const [loadError, setLoadError] = useState<unknown>(null);
  const [editing, setEditing] = useState<Schedule | "new" | null>(null);

  const fetchData = useCallback(async (): Promise<Data> => {
    const [doctors, locations, schedules] = await Promise.all([
      clinicApi.doctors(org.organizationId),
      clinicApi.locations(org.organizationId),
      clinicApi.schedules(org.organizationId, doctorId),
    ]);
    return { doctor: doctors.find((d) => d.id === doctorId) ?? null, locations, schedules };
  }, [org.organizationId, doctorId]);

  const reload = useCallback(async () => {
    try {
      setData(await fetchData());
    } catch (err) {
      setLoadError(err);
    }
  }, [fetchData]);

  useEffect(() => {
    let cancelled = false;
    fetchData().then(
      (d) => !cancelled && setData(d),
      (err) => !cancelled && setLoadError(err),
    );
    return () => {
      cancelled = true;
    };
  }, [fetchData]);

  function reportKept(change: ScheduleChange, message: string) {
    toast.success(message);
    if (change.bookedSessionsKept > 0) {
      toast.info(format(c.schedules.keptNotice, { count: formatNumber(locale, change.bookedSessionsKept) }), { duration: 10000 });
    }
  }

  async function remove(schedule: Schedule) {
    try {
      reportKept(await clinicApi.deleteSchedule(org.organizationId, doctorId, schedule.id), c.schedules.deleted);
      await reload();
    } catch (err) {
      toast.error(errorMessage(err));
    }
  }

  const locationName = (id: string) => data?.locations.find((l) => l.id === id)?.name ?? "";
  const activeLocations = data?.locations.filter((l) => l.isActive) ?? [];

  return (
    <div>
      <Link href={`/o/${org.slug}/clinic`} className="text-sm text-primary underline-offset-4 hover:underline">
        {c.doctors.title}
      </Link>
      <div className="mt-2 mb-4 flex flex-wrap items-center justify-between gap-3">
        <h2 className="text-lg font-semibold">
          {data?.doctor?.name}
          <span className="font-normal text-muted-foreground">, {c.schedules.title}</span>
        </h2>
        {canEdit && data && activeLocations.length > 0 && <Button onClick={() => setEditing("new")}>{c.schedules.add}</Button>}
      </div>
      {loadError ? <FormMessage>{errorMessage(loadError)}</FormMessage> : null}
      {canEdit && data && activeLocations.length === 0 && (
        <FormMessage>
          {c.schedules.needChamber}{" "}
          <Link href={`/o/${org.slug}/clinic/chambers`} className="underline">
            {c.chambers.add}
          </Link>
        </FormMessage>
      )}
      {data && data.schedules.length === 0 && <p className="rounded-lg border border-dashed bg-card px-4 py-6 text-muted-foreground">{c.doctors.noSchedules}</p>}
      {data && data.schedules.length > 0 && (
        <ul className="divide-y rounded-lg border bg-card">
          {data.schedules.map((s) => (
            <li key={s.id} className="flex flex-wrap items-center justify-between gap-3 px-4 py-3">
              <div>
                <p className="font-medium">
                  {c.weekdays[s.weekday]}, {formatTime(locale, s.startTime)}–{formatTime(locale, s.endTime)}
                </p>
                <p className="text-sm text-muted-foreground">
                  {locationName(s.locationId)}, {c.schedules.capacity}: {formatNumber(locale, s.serialCapacity)}
                  {s.feeNew != null && `, ${c.visitTypes.new} ${formatMoney(locale, s.feeNew)}`}
                  {s.feeFollowUp != null && `, ${c.visitTypes.follow_up} ${formatMoney(locale, s.feeFollowUp)}`}
                </p>
              </div>
              {canEdit && (
                <div className="flex gap-2">
                  <Button size="sm" variant="outline" onClick={() => setEditing(s)}>
                    {c.common.edit}
                  </Button>
                  <Button size="sm" variant="ghost" className="text-destructive" onClick={() => remove(s)}>
                    {c.schedules.delete}
                  </Button>
                </div>
              )}
            </li>
          ))}
        </ul>
      )}
      {editing && data && (
        <ScheduleDialog
          key={editing === "new" ? "new" : editing.id}
          schedule={editing === "new" ? null : editing}
          locations={activeLocations}
          today={today}
          onClose={() => setEditing(null)}
          onSave={async (input) => {
            const change =
              editing === "new"
                ? await clinicApi.createSchedule(org.organizationId, doctorId, input)
                : await clinicApi.updateSchedule(org.organizationId, doctorId, editing.id, input);
            reportKept(change, c.schedules.saved);
            setEditing(null);
            await reload();
          }}
        />
      )}
    </div>
  );
}

function ScheduleDialog({
  schedule,
  locations,
  today,
  onClose,
  onSave,
}: {
  schedule: Schedule | null;
  locations: Location[];
  today: string;
  onClose: () => void;
  onSave: (input: ScheduleInput) => Promise<void>;
}) {
  const { t, errorMessage } = useI18n();
  const c = t.clinic;
  const [weekday, setWeekday] = useState(String(schedule?.weekday ?? 6));
  const [locationId, setLocationId] = useState(schedule?.locationId ?? locations[0]?.id ?? "");
  const [start, setStart] = useState(schedule?.startTime ?? "17:00");
  const [end, setEnd] = useState(schedule?.endTime ?? "21:00");
  const [capacity, setCapacity] = useState(String(schedule?.serialCapacity ?? 20));
  const [feeNew, setFeeNew] = useState(schedule?.feeNew?.toString() ?? "");
  const [feeFollowUp, setFeeFollowUp] = useState(schedule?.feeFollowUp?.toString() ?? "");
  const [feeReport, setFeeReport] = useState(schedule?.feeReport?.toString() ?? "");
  const [validFrom, setValidFrom] = useState(schedule?.validFrom ?? today);
  const [validTo, setValidTo] = useState(schedule?.validTo ?? "");
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await onSave({
        locationId,
        weekday: Number(weekday),
        startTime: start,
        endTime: end,
        serialCapacity: Number(capacity),
        feeNew: numberOrNull(feeNew),
        feeFollowUp: numberOrNull(feeFollowUp),
        feeReport: numberOrNull(feeReport),
        validFrom,
        validTo: validTo || null,
      });
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  }

  const fe = (f: string) => (error instanceof ApiError ? error.fieldError(f) : undefined);

  return (
    <Dialog open onOpenChange={(next) => !next && onClose()}>
      <DialogContent className="max-h-[90dvh] overflow-y-auto">
        <form onSubmit={submit} className="grid gap-4" noValidate>
          <DialogHeader>
            <DialogTitle>{schedule ? c.common.edit : c.schedules.add}</DialogTitle>
          </DialogHeader>
          <div className="grid grid-cols-2 gap-3">
            <NativeSelect label={c.schedules.weekday} value={weekday} onChange={(e) => setWeekday(e.target.value)}>
              {c.weekdays.map((name, i) => (
                <option key={name} value={i}>
                  {name}
                </option>
              ))}
            </NativeSelect>
            <NativeSelect label={c.schedules.chamber} value={locationId} onChange={(e) => setLocationId(e.target.value)}>
              {locations.map((l) => (
                <option key={l.id} value={l.id}>
                  {l.name}
                </option>
              ))}
            </NativeSelect>
            <Field label={c.schedules.start} type="time" required value={start} onChange={(e) => setStart(e.target.value)} error={fe("startTime")} />
            <Field label={c.schedules.end} type="time" required value={end} onChange={(e) => setEnd(e.target.value)} error={fe("endTime")} />
          </div>
          <Field label={c.schedules.capacity} inputMode="numeric" required value={capacity} onChange={(e) => setCapacity(e.target.value)} error={fe("serialCapacity")} />
          <div className="grid grid-cols-3 gap-3">
            <Field label={c.schedules.feeNew} inputMode="numeric" value={feeNew} onChange={(e) => setFeeNew(e.target.value)} error={fe("feeNew")} />
            <Field label={c.schedules.feeFollowUp} inputMode="numeric" value={feeFollowUp} onChange={(e) => setFeeFollowUp(e.target.value)} error={fe("feeFollowUp")} />
            <Field label={c.schedules.feeReport} inputMode="numeric" value={feeReport} onChange={(e) => setFeeReport(e.target.value)} error={fe("feeReport")} />
          </div>
          <div className="grid grid-cols-2 gap-3">
            <Field label={c.schedules.validFrom} type="date" required value={validFrom} onChange={(e) => setValidFrom(e.target.value)} error={fe("validFrom")} />
            <Field label={c.schedules.validTo} hint={c.schedules.validToHint} type="date" value={validTo} onChange={(e) => setValidTo(e.target.value)} error={fe("validTo")} />
          </div>
          <FormMessage>{error ? errorMessage(error) : null}</FormMessage>
          <DialogFooter>
            <Button type="button" variant="outline" onClick={onClose}>
              {c.common.cancel}
            </Button>
            <Button type="submit" disabled={busy}>
              {c.common.save}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  );
}
