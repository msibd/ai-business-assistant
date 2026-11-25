"use client";

import { useCallback, useEffect, useState } from "react";
import Link from "next/link";
import { ChevronLeft, ChevronRight, Phone } from "lucide-react";
import { toast } from "sonner";
import { BookingDialog, CancelDialog, RescheduleDialog } from "@/components/clinic/appointment-dialogs";
import { FormMessage } from "@/components/form";
import { NativeSelect } from "@/components/native-select";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { clinicApi, type Appointment, type Doctor, type Service, type Session } from "@/lib/api";
import { useClinicToday } from "@/lib/clinic";
import { addDays, format, formatDay, formatMoney, formatNumber, formatTime, useI18n } from "@/lib/i18n";
import { hasRole, useOrg } from "@/lib/org";
import { cn } from "@/lib/utils";

type DayData = { sessions: Session[]; appointments: Appointment[]; doctors: Doctor[]; services: Service[] };

const statusTone: Record<Appointment["status"], string> = {
  booked: "bg-secondary text-secondary-foreground",
  arrived: "bg-marigold/20 text-foreground",
  seen: "bg-accent text-accent-foreground",
  no_show: "bg-muted text-muted-foreground",
  cancelled: "bg-muted text-muted-foreground line-through",
};

/**
 * Reception's main screen: one day's sessions with their serials. Agents mark patients as they arrive and are
 * seen, add walk-ins and give new serials. Viewers can only look.
 */
export default function QueuePage() {
  const { t, locale, errorMessage } = useI18n();
  const c = t.clinic;
  const org = useOrg();
  const today = useClinicToday(org.organizationId);
  const canAct = hasRole(org.role, "agent");

  const [chosenDate, setChosenDate] = useState<string | null>(null);
  const date = chosenDate ?? today;
  const [doctorId, setDoctorId] = useState("");
  const [data, setData] = useState<DayData | null>(null);
  const [loadError, setLoadError] = useState<unknown>(null);
  const [bookingOpen, setBookingOpen] = useState(false);
  const [bookingSessionId, setBookingSessionId] = useState<string | undefined>();
  const [cancelling, setCancelling] = useState<Appointment | null>(null);
  const [rescheduling, setRescheduling] = useState<Appointment | null>(null);
  const [pendingId, setPendingId] = useState<string | null>(null);

  const fetchDay = useCallback(
    async (): Promise<DayData> => {
      const [sessions, appointments, doctors, services] = await Promise.all([
        clinicApi.sessions(org.organizationId, date, date, doctorId || undefined),
        clinicApi.appointments(org.organizationId, date, doctorId || undefined),
        clinicApi.doctors(org.organizationId),
        clinicApi.services(org.organizationId),
      ]);
      return { sessions, appointments, doctors, services };
    },
    [org.organizationId, date, doctorId],
  );

  const reload = useCallback(async () => {
    try {
      setData(await fetchDay());
      setLoadError(null);
    } catch (err) {
      setLoadError(err);
    }
  }, [fetchDay]);

  useEffect(() => {
    let cancelled = false;
    fetchDay().then(
      (d) => {
        if (cancelled) return;
        setData(d);
        setLoadError(null);
      },
      (err) => !cancelled && setLoadError(err),
    );
    return () => {
      cancelled = true;
    };
  }, [fetchDay]);

  async function act(appointment: Appointment, action: "arrived" | "seen" | "no-show") {
    setPendingId(appointment.id);
    try {
      await clinicApi.setStatus(org.organizationId, appointment.id, action);
      await reload();
    } catch (err) {
      toast.error(errorMessage(err));
    } finally {
      setPendingId(null);
    }
  }

  async function toggleSession(session: Session) {
    try {
      await clinicApi.setSessionOpen(org.organizationId, session.id, session.status !== "open");
      toast.success(c.queue.updated);
      await reload();
    } catch (err) {
      toast.error(errorMessage(err));
    }
  }

  const isToday = date === today;
  const isPast = date < today;
  const activeDoctors = data?.doctors.filter((d) => d.isActive) ?? [];

  return (
    <section>
      <div className="mb-6 flex flex-wrap items-end justify-between gap-4">
        <div>
          <h1 className="text-2xl font-semibold tracking-tight">{c.queue.title}</h1>
          <p className="mt-1 text-muted-foreground">{formatDay(locale, date)}</p>
        </div>
        {canAct && !isPast && (
          <Button
            size="lg"
            className="h-10 px-4 text-base"
            onClick={() => {
              setBookingSessionId(undefined);
              setBookingOpen(true);
            }}
          >
            {c.queue.newSerial}
          </Button>
        )}
      </div>

      <div className="mb-6 flex flex-wrap items-end gap-3">
        <div className="flex items-center gap-1">
          <Button variant="outline" size="icon-lg" aria-label={c.queue.previousDay} onClick={() => setChosenDate(addDays(date, -1))}>
            <ChevronLeft />
          </Button>
          <input
            type="date"
            aria-label={c.queue.date}
            value={date}
            onChange={(e) => e.target.value && setChosenDate(e.target.value)}
            className="h-9 rounded-lg border border-input bg-card px-2 text-base"
          />
          <Button variant="outline" size="icon-lg" aria-label={c.queue.nextDay} onClick={() => setChosenDate(addDays(date, 1))}>
            <ChevronRight />
          </Button>
          {!isToday && (
            <Button variant="ghost" onClick={() => setChosenDate(null)}>
              {c.queue.today}
            </Button>
          )}
        </div>
        {activeDoctors.length > 1 && (
          <NativeSelect aria-label={c.leave.doctor} value={doctorId} onChange={(e) => setDoctorId(e.target.value)} className="h-9">
            <option value="">{c.common.allDoctors}</option>
            {activeDoctors.map((d) => (
              <option key={d.id} value={d.id}>
                {d.name}
              </option>
            ))}
          </NativeSelect>
        )}
      </div>

      {loadError ? <FormMessage>{errorMessage(loadError)}</FormMessage> : null}
      {!data && !loadError && <p className="text-muted-foreground">{t.common.loading}</p>}

      {data && data.sessions.length === 0 && (
        <div className="rounded-lg border border-dashed bg-card px-6 py-10 text-center">
          <p className="font-medium">{c.queue.noSessions}</p>
          <p className="mt-1 text-muted-foreground">{c.queue.noSessionsHint}</p>
          {hasRole(org.role, "admin") && (
            <Button nativeButton={false} render={<Link href={`/o/${org.slug}/clinic`} />} variant="outline" className="mt-4">
              {c.queue.goToSetup}
            </Button>
          )}
        </div>
      )}

      <div className="grid gap-6">
        {data?.sessions.map((session) => {
          const patients = data.appointments.filter((a) => a.sessionId === session.id);
          const closed = session.status !== "open";
          return (
            <article key={session.id} className="overflow-hidden rounded-lg border bg-card">
              <header className="flex flex-wrap items-center justify-between gap-3 border-b px-4 py-3">
                <div>
                  <h2 className="font-semibold">
                    {session.doctorName}
                    <span className="font-normal text-muted-foreground">, {session.locationName}</span>
                  </h2>
                  <p className="text-sm text-muted-foreground">
                    {formatTime(locale, session.startTime)}–{formatTime(locale, session.endTime)},{" "}
                    {format(c.queue.seats, { free: formatNumber(locale, session.free), capacity: formatNumber(locale, session.capacity) })}
                  </p>
                </div>
                <div className="flex items-center gap-2">
                  {closed && <Badge variant="secondary">{c.queue.closedBadge}</Badge>}
                  {canAct && !isPast && (
                    <>
                      {!closed && session.free > 0 && (
                        <Button
                          size="sm"
                          onClick={() => {
                            setBookingSessionId(session.id);
                            setBookingOpen(true);
                          }}
                        >
                          {c.queue.newSerial}
                        </Button>
                      )}
                      <Button size="sm" variant="ghost" onClick={() => toggleSession(session)}>
                        {closed ? c.queue.reopenBooking : c.queue.stopBooking}
                      </Button>
                    </>
                  )}
                </div>
              </header>

              {patients.length === 0 ? (
                <p className="px-4 py-4 text-sm text-muted-foreground">{c.queue.noPatients}</p>
              ) : (
                <ol className="divide-y">
                  {patients.map((a) => {
                    const busy = pendingId === a.id;
                    return (
                      <li key={a.id} className={cn("grid gap-2 px-4 py-3 sm:grid-cols-[3.5rem_1fr_auto] sm:items-center", a.status === "cancelled" && "opacity-60")}>
                        <span className="text-2xl font-semibold tabular-nums text-primary" aria-label={`${c.queue.serial} ${a.serialNo}`}>
                          {formatNumber(locale, a.serialNo)}
                        </span>
                        <div className="min-w-0">
                          <p className="font-medium">
                            {a.patientName}
                            {a.patientAge != null && <span className="font-normal text-muted-foreground">, {formatNumber(locale, a.patientAge)}</span>}
                          </p>
                          <p className="flex flex-wrap items-center gap-x-3 text-sm text-muted-foreground">
                            <a href={`tel:${a.patientPhone}`} className="inline-flex items-center gap-1 hover:text-foreground">
                              <Phone className="size-3.5" aria-hidden />
                              {a.patientPhone.replace(/^\+880/, "0")}
                            </a>
                            <span>{c.visitTypes[a.visitType]}{a.serviceName ? `, ${a.serviceName}` : ""}</span>
                            {a.fee != null && <span>{formatMoney(locale, a.fee)}</span>}
                            <span>
                              {c.queue.code} <span className="font-mono">{a.bookingCode}</span>
                            </span>
                            {a.source === "walk_in" && <span>{c.queue.walkInLabel}</span>}
                          </p>
                        </div>
                        <div className="flex flex-wrap items-center gap-2 sm:justify-end">
                          <span className={cn("rounded-md px-2 py-0.5 text-sm", statusTone[a.status])}>{c.statuses[a.status]}</span>
                          {canAct && a.status === "booked" && (
                            <>
                              <Button size="sm" disabled={busy} onClick={() => act(a, "arrived")}>
                                {c.queue.markArrived}
                              </Button>
                              <Button size="sm" variant="ghost" disabled={busy} onClick={() => act(a, "no-show")}>
                                {c.queue.markNoShow}
                              </Button>
                              {!isPast && (
                                <Button size="sm" variant="ghost" disabled={busy} onClick={() => setRescheduling(a)}>
                                  {c.queue.reschedule}
                                </Button>
                              )}
                            </>
                          )}
                          {canAct && a.status === "arrived" && (
                            <Button size="sm" disabled={busy} onClick={() => act(a, "seen")}>
                              {c.queue.markSeen}
                            </Button>
                          )}
                          {canAct && (a.status === "booked" || a.status === "arrived") && (
                            <Button size="sm" variant="ghost" className="text-destructive" disabled={busy} onClick={() => setCancelling(a)}>
                              {c.queue.cancelAppointment}
                            </Button>
                          )}
                        </div>
                      </li>
                    );
                  })}
                </ol>
              )}
            </article>
          );
        })}
      </div>

      {data && (
        <BookingDialog
          open={bookingOpen}
          onOpenChange={setBookingOpen}
          orgId={org.organizationId}
          sessions={data.sessions}
          services={data.services.filter((s) => s.isActive)}
          isToday={isToday}
          defaultSessionId={bookingSessionId}
          onBooked={reload}
        />
      )}
      <CancelDialog appointment={cancelling} orgId={org.organizationId} onClose={() => setCancelling(null)} onDone={reload} />
      <RescheduleDialog appointment={rescheduling} orgId={org.organizationId} minDate={today} onClose={() => setRescheduling(null)} onDone={reload} />
    </section>
  );
}
