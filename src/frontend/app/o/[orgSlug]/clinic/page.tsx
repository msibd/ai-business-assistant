"use client";

import { useCallback, useEffect, useState } from "react";
import Link from "next/link";
import { Check } from "lucide-react";
import { toast } from "sonner";
import { FormDialog } from "@/components/clinic/form-dialog";
import { SetupList } from "@/components/clinic/setup-list";
import { FormMessage } from "@/components/form";
import { Button } from "@/components/ui/button";
import { clinicApi, type Doctor, type Location } from "@/lib/api";
import { useI18n } from "@/lib/i18n";
import { hasRole, useOrg } from "@/lib/org";
import { cn } from "@/lib/utils";

type Setup = { doctors: Doctor[]; locations: Location[]; scheduledDoctorIds: Set<string> };

/** Doctors tab, with the three-step setup checklist on top until the clinic can take bookings. */
export default function DoctorsPage() {
  const { t, errorMessage } = useI18n();
  const c = t.clinic;
  const org = useOrg();
  const canEdit = hasRole(org.role, "admin");
  const [setup, setSetup] = useState<Setup | null>(null);
  const [loadError, setLoadError] = useState<unknown>(null);
  const [editing, setEditing] = useState<Doctor | "new" | null>(null);

  const fetchSetup = useCallback(async (): Promise<Setup> => {
    const [doctors, locations] = await Promise.all([clinicApi.doctors(org.organizationId), clinicApi.locations(org.organizationId)]);
    const schedules = await Promise.all(doctors.filter((d) => d.isActive).map((d) => clinicApi.schedules(org.organizationId, d.id)));
    return { doctors, locations, scheduledDoctorIds: new Set(schedules.flat().map((s) => s.doctorId)) };
  }, [org.organizationId]);

  const reload = useCallback(async () => {
    try {
      setSetup(await fetchSetup());
    } catch (err) {
      setLoadError(err);
    }
  }, [fetchSetup]);

  useEffect(() => {
    let cancelled = false;
    fetchSetup().then(
      (s) => !cancelled && setSetup(s),
      (err) => !cancelled && setLoadError(err),
    );
    return () => {
      cancelled = true;
    };
  }, [fetchSetup]);

  async function toggle(doctor: Doctor) {
    try {
      await clinicApi.setDoctorActive(org.organizationId, doctor.id, !doctor.isActive);
      await reload();
    } catch (err) {
      toast.error(errorMessage(err));
    }
  }

  const steps = setup && [
    { done: setup.locations.some((l) => l.isActive), label: c.setup.checklist.chamber, href: `/o/${org.slug}/clinic/chambers` },
    { done: setup.doctors.some((d) => d.isActive), label: c.setup.checklist.doctor, href: null },
    { done: setup.scheduledDoctorIds.size > 0, label: c.setup.checklist.schedule, href: null },
  ];
  const allDone = steps?.every((s) => s.done);

  return (
    <div className="grid gap-8">
      {steps && !allDone && (
        <div className="rounded-lg border bg-card p-5">
          <h2 className="font-semibold">{c.setup.checklistTitle}</h2>
          <ol className="mt-3 grid gap-2">
            {steps.map((step, i) => (
              <li key={step.label} className="flex items-center gap-3">
                <span
                  className={cn(
                    "flex size-6 shrink-0 items-center justify-center rounded-full border text-sm",
                    step.done ? "border-primary bg-primary text-primary-foreground" : "border-input text-muted-foreground",
                  )}
                  aria-hidden
                >
                  {step.done ? <Check className="size-3.5" /> : i + 1}
                </span>
                {step.href && !step.done ? (
                  <Link href={step.href} className="text-primary underline-offset-4 hover:underline">
                    {step.label}
                  </Link>
                ) : (
                  <span className={step.done ? "text-muted-foreground line-through" : ""}>{step.label}</span>
                )}
              </li>
            ))}
          </ol>
        </div>
      )}
      {steps && allDone && <FormMessage tone="success">{c.setup.checklistDone}</FormMessage>}

      <div>
        <div className="mb-3 flex items-center justify-between gap-3">
          <h2 className="text-lg font-semibold">{c.doctors.title}</h2>
          {canEdit && <Button onClick={() => setEditing("new")}>{c.doctors.add}</Button>}
        </div>
        {loadError ? <FormMessage>{errorMessage(loadError)}</FormMessage> : null}
        <SetupList
          items={setup?.doctors ?? null}
          empty={c.doctors.empty}
          canEdit={canEdit}
          title={(d) => (d.title ? `${d.name}, ${d.title}` : d.name)}
          details={(d) => [d.qualifications, d.specialty].filter(Boolean).join(", ") || null}
          extraActions={(d) => (
            <Button size="sm" variant={setup?.scheduledDoctorIds.has(d.id) ? "ghost" : "default"} nativeButton={false} render={<Link href={`/o/${org.slug}/clinic/doctors/${d.id}`} />}>
              {c.doctors.manageSchedule}
            </Button>
          )}
          onEdit={(d) => setEditing(d)}
          onToggleActive={toggle}
        />
      </div>

      {editing && (
        <FormDialog
          key={editing === "new" ? "new" : editing.id}
          open
          title={editing === "new" ? c.doctors.add : c.common.edit}
          submitLabel={c.common.save}
          fields={[
            { name: "name", label: c.doctors.name, placeholder: c.doctors.namePlaceholder, required: true, maxLength: 200 },
            { name: "title", label: c.doctors.doctorTitle, maxLength: 100 },
            { name: "qualifications", label: c.doctors.qualifications, maxLength: 500 },
            { name: "specialty", label: c.doctors.specialty, maxLength: 100 },
          ]}
          initial={
            editing === "new"
              ? {}
              : { name: editing.name, title: editing.title ?? "", qualifications: editing.qualifications ?? "", specialty: editing.specialty ?? "" }
          }
          onClose={() => setEditing(null)}
          onSubmit={async (v) => {
            const input = { name: v.name ?? "", title: v.title || null, qualifications: v.qualifications || null, specialty: v.specialty || null };
            if (editing === "new") await clinicApi.createDoctor(org.organizationId, input);
            else await clinicApi.updateDoctor(org.organizationId, editing.id, input);
            toast.success(c.doctors.saved);
            setEditing(null);
            await reload();
          }}
        />
      )}
    </div>
  );
}
