"use client";

import { useCallback, useEffect, useState } from "react";
import { toast } from "sonner";
import { FormDialog } from "@/components/clinic/form-dialog";
import { SetupList } from "@/components/clinic/setup-list";
import { FormMessage } from "@/components/form";
import { Button } from "@/components/ui/button";
import { clinicApi, type Service } from "@/lib/api";
import { numberOrNull, splitList } from "@/lib/clinic";
import { formatMoney, formatNumber, useI18n } from "@/lib/i18n";
import { hasRole, useOrg } from "@/lib/org";

export default function ServicesPage() {
  const { t, locale, errorMessage } = useI18n();
  const c = t.clinic;
  const org = useOrg();
  const canEdit = hasRole(org.role, "admin");
  const [items, setItems] = useState<Service[] | null>(null);
  const [loadError, setLoadError] = useState<unknown>(null);
  const [editing, setEditing] = useState<Service | "new" | null>(null);

  const reload = useCallback(async () => {
    try {
      setItems(await clinicApi.services(org.organizationId));
    } catch (err) {
      setLoadError(err);
    }
  }, [org.organizationId]);

  useEffect(() => {
    let cancelled = false;
    clinicApi.services(org.organizationId).then(
      (list) => !cancelled && setItems(list),
      (err) => !cancelled && setLoadError(err),
    );
    return () => {
      cancelled = true;
    };
  }, [org.organizationId]);

  async function toggle(service: Service) {
    try {
      await clinicApi.setServiceActive(org.organizationId, service.id, !service.isActive);
      await reload();
    } catch (err) {
      toast.error(errorMessage(err));
    }
  }

  const feeRange = (s: Service) =>
    s.feeFrom != null && s.feeTo != null && s.feeTo !== s.feeFrom
      ? `${formatMoney(locale, s.feeFrom)}–${formatMoney(locale, s.feeTo)}`
      : formatMoney(locale, s.feeFrom ?? s.feeTo);

  return (
    <div>
      <div className="mb-3 flex items-center justify-between gap-3">
        <h2 className="text-lg font-semibold">{c.services.title}</h2>
        {canEdit && <Button onClick={() => setEditing("new")}>{c.services.add}</Button>}
      </div>
      {loadError ? <FormMessage>{errorMessage(loadError)}</FormMessage> : null}
      <SetupList
        items={items}
        empty={c.services.empty}
        canEdit={canEdit}
        title={(s) => s.name}
        details={(s) => (
          <>
            {feeRange(s)}
            {s.typicalVisits != null && <span className="ml-2">{c.services.visits}: {formatNumber(locale, s.typicalVisits)}</span>}
            {s.aliases.length > 0 && <span className="ml-2">({s.aliases.join(", ")})</span>}
          </>
        )}
        onEdit={(s) => setEditing(s)}
        onToggleActive={toggle}
      />
      {editing && (
        <FormDialog
          key={editing === "new" ? "new" : editing.id}
          open
          title={editing === "new" ? c.services.add : c.common.edit}
          submitLabel={c.common.save}
          fields={[
            { name: "name", label: c.services.name, placeholder: c.services.namePlaceholder, required: true, maxLength: 200 },
            { name: "feeFrom", label: c.services.feeFrom, inputMode: "numeric" },
            { name: "feeTo", label: c.services.feeTo, inputMode: "numeric" },
            { name: "typicalVisits", label: c.services.visits, inputMode: "numeric" },
            { name: "aliases", label: c.services.aliases, hint: c.services.aliasesHint },
          ]}
          initial={
            editing === "new"
              ? {}
              : {
                  name: editing.name,
                  feeFrom: editing.feeFrom?.toString() ?? "",
                  feeTo: editing.feeTo?.toString() ?? "",
                  typicalVisits: editing.typicalVisits?.toString() ?? "",
                  aliases: editing.aliases.join(", "),
                }
          }
          onClose={() => setEditing(null)}
          onSubmit={async (v) => {
            const input = {
              name: v.name ?? "",
              feeFrom: numberOrNull(v.feeFrom ?? ""),
              feeTo: numberOrNull(v.feeTo ?? ""),
              typicalVisits: numberOrNull(v.typicalVisits ?? ""),
              aliases: splitList(v.aliases ?? ""),
            };
            if (editing === "new") await clinicApi.createService(org.organizationId, input);
            else await clinicApi.updateService(org.organizationId, editing.id, input);
            toast.success(c.services.saved);
            setEditing(null);
            await reload();
          }}
        />
      )}
    </div>
  );
}
