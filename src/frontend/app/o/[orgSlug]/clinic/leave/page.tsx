"use client";

import { useCallback, useEffect, useState, type FormEvent } from "react";
import { toast } from "sonner";
import { Field, FormMessage } from "@/components/form";
import { NativeSelect } from "@/components/native-select";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { ApiError, clinicApi, type Doctor, type Location, type OverrideChange, type OverrideInput, type OverrideKind, type ScheduleOverride } from "@/lib/api";
import { useClinicToday } from "@/lib/clinic";
import { format, formatDay, formatNumber, formatTime, useI18n } from "@/lib/i18n";
import { hasRole, useOrg } from "@/lib/org";

type Data = { overrides: ScheduleOverride[]; doctors: Doctor[]; locations: Location[] };

/** Doctor leave and changed hours for single dates. Shows how many booked patients need a call. */
export default function LeavePage() {
  const { t, locale, errorMessage } = useI18n();
  const c = t.clinic;
  const org = useOrg();
  const canEdit = hasRole(org.role, "admin");
  const today = useClinicToday(org.organizationId);
  const [data, setData] = useState<Data | null>(null);
  const [loadError, setLoadError] = useState<unknown>(null);
  const [adding, setAdding] = useState(false);

  const fetchData = useCallback(async (): Promise<Data> => {
    const [overrides, doctors, locations] = await Promise.all([
      clinicApi.overrides(org.organizationId),
      clinicApi.doctors(org.organizationId),
      clinicApi.locations(org.organizationId),
    ]);
    return { overrides, doctors, locations };
  }, [org.organizationId]);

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

  function report(change: OverrideChange, message: string) {
    toast.success(message);
    if (change.affectedBookings > 0) {
      toast.warning(format(c.leave.affected, { count: formatNumber(locale, change.affectedBookings) }), { duration: 15000 });
    }
  }

  async function remove(item: ScheduleOverride) {
    try {
      report(await clinicApi.deleteOverride(org.organizationId, item.id), c.leave.removed);
      await reload();
    } catch (err) {
      toast.error(errorMessage(err));
    }
  }

  const doctorName = (id: string) => data?.doctors.find((d) => d.id === id)?.name ?? "";
  const locationName = (id: string | null) => (id ? (data?.locations.find((l) => l.id === id)?.name ?? "") : c.common.allChambers);

  return (
    <div>
      <div className="mb-3 flex items-center justify-between gap-3">
        <h2 className="text-lg font-semibold">{c.leave.title}</h2>
        {canEdit && data && data.doctors.some((d) => d.isActive) && <Button onClick={() => setAdding(true)}>{c.leave.add}</Button>}
      </div>
      {loadError ? <FormMessage>{errorMessage(loadError)}</FormMessage> : null}
      {data && data.overrides.length === 0 && <p className="rounded-lg border border-dashed bg-card px-4 py-6 text-muted-foreground">{c.leave.empty}</p>}
      {data && data.overrides.length > 0 && (
        <ul className="divide-y rounded-lg border bg-card">
          {data.overrides.map((o) => (
            <li key={o.id} className="flex flex-wrap items-center justify-between gap-3 px-4 py-3">
              <div>
                <p className="font-medium">
                  {formatDay(locale, o.date)}, {doctorName(o.doctorId)}
                </p>
                <p className="text-sm text-muted-foreground">
                  {c.leave.kinds[o.kind]}
                  {o.kind === "changed" && o.startTime && o.endTime && `: ${formatTime(locale, o.startTime)}–${formatTime(locale, o.endTime)}, ${formatNumber(locale, o.serialCapacity ?? 0)}`}
                  {`, ${locationName(o.locationId)}`}
                  {o.note && `, ${o.note}`}
                </p>
              </div>
              {canEdit && (
                <Button size="sm" variant="ghost" className="text-destructive" onClick={() => remove(o)}>
                  {c.leave.remove}
                </Button>
              )}
            </li>
          ))}
        </ul>
      )}
      {adding && data && (
        <OverrideDialog
          doctors={data.doctors.filter((d) => d.isActive)}
          locations={data.locations.filter((l) => l.isActive)}
          today={today}
          onClose={() => setAdding(false)}
          onSave={async (input) => {
            report(await clinicApi.createOverride(org.organizationId, input), c.leave.saved);
            setAdding(false);
            await reload();
          }}
        />
      )}
    </div>
  );
}

function OverrideDialog({
  doctors,
  locations,
  today,
  onClose,
  onSave,
}: {
  doctors: Doctor[];
  locations: Location[];
  today: string;
  onClose: () => void;
  onSave: (input: OverrideInput) => Promise<void>;
}) {
  const { t, errorMessage } = useI18n();
  const c = t.clinic;
  const [doctorId, setDoctorId] = useState(doctors[0]?.id ?? "");
  const [locationId, setLocationId] = useState("");
  const [date, setDate] = useState(today);
  const [kind, setKind] = useState<OverrideKind>("closed");
  const [start, setStart] = useState("10:00");
  const [end, setEnd] = useState("13:00");
  const [capacity, setCapacity] = useState("10");
  const [note, setNote] = useState("");
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const changed = kind === "changed";
      await onSave({
        doctorId,
        locationId: locationId || null,
        date,
        kind,
        startTime: changed ? start : null,
        endTime: changed ? end : null,
        serialCapacity: changed ? Number(capacity) : null,
        note: note.trim() || null,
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
            <DialogTitle>{c.leave.add}</DialogTitle>
          </DialogHeader>
          <NativeSelect label={c.leave.doctor} value={doctorId} onChange={(e) => setDoctorId(e.target.value)}>
            {doctors.map((d) => (
              <option key={d.id} value={d.id}>
                {d.name}
              </option>
            ))}
          </NativeSelect>
          <NativeSelect label={c.leave.chamber} value={locationId} onChange={(e) => setLocationId(e.target.value)}>
            <option value="">{c.common.allChambers}</option>
            {locations.map((l) => (
              <option key={l.id} value={l.id}>
                {l.name}
              </option>
            ))}
          </NativeSelect>
          <div className="grid grid-cols-2 gap-3">
            <Field label={c.leave.date} type="date" min={today} required value={date} onChange={(e) => setDate(e.target.value)} error={fe("date")} />
            <NativeSelect label={c.leave.kind} value={kind} onChange={(e) => setKind(e.target.value as OverrideKind)}>
              <option value="closed">{c.leave.kinds.closed}</option>
              <option value="changed">{c.leave.kinds.changed}</option>
            </NativeSelect>
          </div>
          {kind === "changed" && (
            <div className="grid grid-cols-3 gap-3">
              <Field label={c.schedules.start} type="time" value={start} onChange={(e) => setStart(e.target.value)} error={fe("startTime")} />
              <Field label={c.schedules.end} type="time" value={end} onChange={(e) => setEnd(e.target.value)} error={fe("endTime")} />
              <Field label={c.schedules.capacity} inputMode="numeric" value={capacity} onChange={(e) => setCapacity(e.target.value)} error={fe("serialCapacity")} />
            </div>
          )}
          <Field label={`${c.leave.note} (${c.common.optional})`} maxLength={300} value={note} onChange={(e) => setNote(e.target.value)} />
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
