"use client";

import { useCallback, useEffect, useState } from "react";
import { toast } from "sonner";
import { FormDialog } from "@/components/clinic/form-dialog";
import { SetupList } from "@/components/clinic/setup-list";
import { FormMessage } from "@/components/form";
import { Button } from "@/components/ui/button";
import { clinicApi, type Location } from "@/lib/api";
import { useI18n } from "@/lib/i18n";
import { hasRole, useOrg } from "@/lib/org";

export default function ChambersPage() {
  const { t, errorMessage } = useI18n();
  const c = t.clinic;
  const org = useOrg();
  const canEdit = hasRole(org.role, "admin");
  const [items, setItems] = useState<Location[] | null>(null);
  const [loadError, setLoadError] = useState<unknown>(null);
  const [editing, setEditing] = useState<Location | "new" | null>(null);

  const reload = useCallback(async () => {
    try {
      setItems(await clinicApi.locations(org.organizationId));
    } catch (err) {
      setLoadError(err);
    }
  }, [org.organizationId]);

  useEffect(() => {
    let cancelled = false;
    clinicApi.locations(org.organizationId).then(
      (list) => !cancelled && setItems(list),
      (err) => !cancelled && setLoadError(err),
    );
    return () => {
      cancelled = true;
    };
  }, [org.organizationId]);

  async function toggle(location: Location) {
    try {
      await clinicApi.setLocationActive(org.organizationId, location.id, !location.isActive);
      await reload();
    } catch (err) {
      toast.error(errorMessage(err));
    }
  }

  return (
    <div>
      <div className="mb-3 flex items-center justify-between gap-3">
        <h2 className="text-lg font-semibold">{c.chambers.title}</h2>
        {canEdit && <Button onClick={() => setEditing("new")}>{c.chambers.add}</Button>}
      </div>
      {loadError ? <FormMessage>{errorMessage(loadError)}</FormMessage> : null}
      <SetupList
        items={items}
        empty={c.chambers.empty}
        canEdit={canEdit}
        title={(l) => l.name}
        details={(l) => (
          <>
            {l.address}
            {l.phone && <span className="ml-2">{l.phone.replace(/^\+880/, "0")}</span>}
            {l.mapUrl && (
              <a href={l.mapUrl} target="_blank" rel="noopener noreferrer" className="ml-2 text-primary underline-offset-4 hover:underline">
                {c.chambers.mapUrl}
              </a>
            )}
          </>
        )}
        onEdit={(l) => setEditing(l)}
        onToggleActive={toggle}
      />
      {editing && (
        <FormDialog
          key={editing === "new" ? "new" : editing.id}
          open
          title={editing === "new" ? c.chambers.add : c.common.edit}
          submitLabel={c.common.save}
          fields={[
            { name: "name", label: c.chambers.name, placeholder: c.chambers.namePlaceholder, required: true, maxLength: 200 },
            { name: "address", label: c.chambers.address, maxLength: 500 },
            { name: "phone", label: c.chambers.phone, hint: c.booking.phoneHint, inputMode: "tel" },
            { name: "mapUrl", label: c.chambers.mapUrl, placeholder: "https://maps.google.com/…", inputMode: "url", maxLength: 500 },
          ]}
          initial={
            editing === "new"
              ? {}
              : { name: editing.name, address: editing.address ?? "", phone: editing.phone?.replace(/^\+880/, "0") ?? "", mapUrl: editing.mapUrl ?? "" }
          }
          onClose={() => setEditing(null)}
          onSubmit={async (v) => {
            const input = { name: v.name ?? "", address: v.address || null, phone: v.phone || null, mapUrl: v.mapUrl || null };
            if (editing === "new") await clinicApi.createLocation(org.organizationId, input);
            else await clinicApi.updateLocation(org.organizationId, editing.id, input);
            toast.success(c.chambers.saved);
            setEditing(null);
            await reload();
          }}
        />
      )}
    </div>
  );
}
