import { t } from "@lingui/core/macro";
import { Trans } from "@lingui/react/macro";
import { Field, FieldLabel } from "@repo/ui/components/Field";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@repo/ui/components/Select";

import type { useSwitchTenant } from "@/shared/hooks/useSwitchTenant";

import { api } from "@/shared/lib/api/client";

interface TenantSelectionProps {
  allowingTenantIds: string[];
  isDisabled: boolean;
  onSwitchTenant: ReturnType<typeof useSwitchTenant>["switchTenant"];
}

export function TenantSelection({ allowingTenantIds, isDisabled, onSwitchTenant }: Readonly<TenantSelectionProps>) {
  const { tenantId: currentTenantId, tenantName: currentTenantName } = import.meta.user_info_env;
  const { data } = api.useQuery("get", "/api/account/tenants");
  // An account the user is invited to but has not joined is left out: choosing it here would accept the invitation.
  // So is an account that does not allow the client, except the one the user is in.
  const tenants = (data?.tenants ?? []).filter(
    (tenant) => !tenant.isNew && (tenant.tenantId === currentTenantId || allowingTenantIds.includes(tenant.tenantId))
  );
  const getTenantLabel = (tenantId: string) =>
    tenants.find((tenant) => tenant.tenantId === tenantId)?.tenantName ?? currentTenantName ?? t`Unnamed account`;

  if (tenants.length < 2) {
    return (
      <div className="flex w-full flex-col gap-1 text-sm">
        <div className="font-medium">
          <Trans>Account</Trans>
        </div>
        <div className="text-muted-foreground">{currentTenantName ?? t`Unnamed account`}</div>
      </div>
    );
  }

  return (
    <Field className="flex w-full flex-col">
      <FieldLabel>{t`Account`}</FieldLabel>
      <Select
        value={currentTenantId ?? ""}
        disabled={isDisabled}
        onValueChange={(tenantId) => {
          const tenant = tenants.find((candidate) => candidate.tenantId === tenantId);
          if (tenant && tenant.tenantId !== currentTenantId) {
            onSwitchTenant(tenant);
          }
        }}
      >
        <SelectTrigger className="w-full" aria-label={t`Account`}>
          <SelectValue>{(tenantId: string) => getTenantLabel(tenantId)}</SelectValue>
        </SelectTrigger>
        <SelectContent>
          {tenants.map((tenant) => (
            <SelectItem key={tenant.tenantId} value={tenant.tenantId}>
              {tenant.tenantName ?? t`Unnamed account`}
            </SelectItem>
          ))}
        </SelectContent>
      </Select>
      <div className="text-sm text-muted-foreground">
        <Trans>The client only gets access to the account you choose here.</Trans>
      </div>
    </Field>
  );
}
