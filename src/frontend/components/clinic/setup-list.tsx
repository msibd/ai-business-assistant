"use client";

import type { ReactNode } from "react";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { useI18n } from "@/lib/i18n";

/** Shared list layout for setup records: name, details, inactive badge, actions. */
export function SetupList<T extends { id: string; isActive: boolean }>({
  items,
  empty,
  canEdit,
  title,
  details,
  extraActions,
  onEdit,
  onToggleActive,
}: {
  items: T[] | null;
  empty: string;
  canEdit: boolean;
  title: (item: T) => ReactNode;
  details?: (item: T) => ReactNode;
  extraActions?: (item: T) => ReactNode;
  onEdit: (item: T) => void;
  onToggleActive: (item: T) => void;
}) {
  const { t } = useI18n();
  const c = t.clinic;

  if (!items) return <p className="text-muted-foreground">{t.common.loading}</p>;
  if (items.length === 0) return <p className="rounded-lg border border-dashed bg-card px-4 py-6 text-muted-foreground">{empty}</p>;

  return (
    <ul className="divide-y rounded-lg border bg-card">
      {items.map((item) => (
        <li key={item.id} className="flex flex-wrap items-center justify-between gap-3 px-4 py-3">
          <div className="min-w-0">
            <p className="font-medium">
              {title(item)}
              {!item.isActive && (
                <Badge variant="secondary" className="ml-2 align-middle">
                  {c.common.inactive}
                </Badge>
              )}
            </p>
            {details && <div className="text-sm text-muted-foreground">{details(item)}</div>}
          </div>
          <div className="flex flex-wrap gap-2">
            {extraActions?.(item)}
            {canEdit && (
              <>
                <Button size="sm" variant="outline" onClick={() => onEdit(item)}>
                  {c.common.edit}
                </Button>
                <Button size="sm" variant="ghost" onClick={() => onToggleActive(item)}>
                  {item.isActive ? c.common.deactivate : c.common.activate}
                </Button>
              </>
            )}
          </div>
        </li>
      ))}
    </ul>
  );
}
