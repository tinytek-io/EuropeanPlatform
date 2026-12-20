import { t } from "@lingui/core/macro";
import { Trans } from "@lingui/react/macro";
import { requireAuthentication } from "@repo/infrastructure/auth/routeGuards";
import { Alert, AlertDescription, AlertTitle } from "@repo/ui/components/Alert";
import { Button } from "@repo/ui/components/Button";
import { Field, FieldLabel } from "@repo/ui/components/Field";
import { Logo } from "@repo/ui/components/Logo";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@repo/ui/components/Select";
import { Skeleton } from "@repo/ui/components/Skeleton";
import { createFileRoute } from "@tanstack/react-router";
import { TriangleAlertIcon } from "lucide-react";

import ErrorPage from "@/federated-modules/errorPages/ErrorPage";
import { useSwitchTenant } from "@/shared/hooks/useSwitchTenant";
import { HorizontalHeroLayout } from "@/shared/layouts/HorizontalHeroLayout";
import { api } from "@/shared/lib/api/client";

export const Route = createFileRoute("/consent/")({
  staticData: { trackingTitle: "Connect AI client" },
  beforeLoad: () => requireAuthentication(),
  validateSearch: (search) => ({ request: typeof search.request === "string" ? search.request : "" }),
  component: function ConsentRoute() {
    return (
      <HorizontalHeroLayout>
        <ConsentForm />
      </HorizontalHeroLayout>
    );
  },
  errorComponent: ErrorPage
});

function getScopeDescription(scope: string) {
  switch (scope) {
    case "mcp":
      return t`Act on your behalf in this account, with the same access you have`;
    case "offline_access":
      return t`Stay connected until you disconnect it`;
    default:
      return scope;
  }
}

function ConsentForm() {
  const { request } = Route.useSearch();

  const { data: consent, isLoading } = api.useQuery(
    "get",
    "/api/account/authorization-server/consent",
    { params: { query: { Request: request } } },
    { retry: false }
  );

  const continueToClient = (data: { redirectUrl: string }) => {
    window.location.href = data.redirectUrl;
  };
  const approveMutation = api.useMutation("post", "/api/account/authorization-server/consent/approve", {
    onSuccess: continueToClient
  });
  const declineMutation = api.useMutation("post", "/api/account/authorization-server/consent/decline", {
    onSuccess: continueToClient
  });
  // Nothing can be decided while the account is being switched: an approval sent before the switch has finished
  // would apply to the account the user is leaving. The page reloads once the switch has succeeded.
  const {
    switchTenant,
    isPending: isSwitchPending,
    isSuccess: isSwitched
  } = useSwitchTenant({ onSuccess: () => window.location.reload() });
  const isSwitchingTenant = isSwitchPending || isSwitched;

  // The buttons stay disabled after a decision, until the browser has left the page.
  const isDecided = approveMutation.isSuccess || declineMutation.isSuccess;
  const isPending = approveMutation.isPending || declineMutation.isPending || isDecided || isSwitchingTenant;

  if (isLoading) {
    return (
      <div className="flex w-full max-w-sm flex-col items-center gap-4 pt-8 pb-4">
        <Skeleton className="size-12 rounded-md" />
        <Skeleton className="h-8 w-full" />
        <Skeleton className="h-32 w-full" />
        <Skeleton className="h-[var(--control-height)] w-full" />
      </div>
    );
  }

  if (!consent) {
    return (
      <div className="flex w-full max-w-sm flex-col items-center gap-4 pt-8 pb-4 text-center">
        <Logo variant="mark" className="size-12" alt={t`Logo`} />
        <h2>
          <Trans>This request has expired</Trans>
        </h2>
        <div className="text-sm text-muted-foreground">
          <Trans>Go back to your AI client and start connecting again.</Trans>
        </div>
      </div>
    );
  }

  return (
    <div className="flex w-full max-w-sm flex-col items-center gap-4 pt-8 pb-4">
      <Logo variant="mark" className="size-12" alt={t`Logo`} />
      <h2 className="text-center">
        <Trans>Connect {consent.clientName}?</Trans>
      </h2>
      <div className="text-center text-sm text-muted-foreground">
        <Trans>
          {consent.clientName} wants access to your account. After you allow it, you are sent to{" "}
          <span className="font-semibold text-foreground">{consent.redirectHostname}</span>.
        </Trans>
      </div>

      {consent.isLocalRedirect && (
        <Alert variant="warning">
          <TriangleAlertIcon />
          <AlertTitle>
            <Trans>This client runs on your own computer</Trans>
          </AlertTitle>
          <AlertDescription>
            <Trans>Any program on your computer could be asking. Only allow this if you just started connecting.</Trans>
          </AlertDescription>
        </Alert>
      )}

      <TenantSelection isDisabled={isPending} onSwitchTenant={switchTenant} />

      <div className="flex w-full flex-col gap-2 text-sm">
        <div className="font-medium">
          <Trans>It will be able to</Trans>
        </div>
        {consent.scopes.map((scope) => (
          <div key={scope} className="text-muted-foreground">
            {getScopeDescription(scope)}
          </div>
        ))}
      </div>

      <Button
        className="mt-4 w-full"
        isPending={approveMutation.isPending}
        disabled={isPending}
        onClick={() => approveMutation.mutate({ body: { request } })}
      >
        <Trans>Allow access</Trans>
      </Button>
      <Button
        variant="outline"
        className="w-full"
        isPending={declineMutation.isPending}
        disabled={isPending}
        onClick={() => declineMutation.mutate({ body: { request } })}
      >
        <Trans>Decline</Trans>
      </Button>
    </div>
  );
}

interface TenantSelectionProps {
  isDisabled: boolean;
  onSwitchTenant: ReturnType<typeof useSwitchTenant>["switchTenant"];
}

function TenantSelection({ isDisabled, onSwitchTenant }: Readonly<TenantSelectionProps>) {
  const { tenantId: currentTenantId, tenantName: currentTenantName } = import.meta.user_info_env;
  const { data } = api.useQuery("get", "/api/account/tenants");
  // An account the user is invited to but has not joined is left out: choosing it here would accept the invitation.
  const tenants = (data?.tenants ?? []).filter((tenant) => !tenant.isNew);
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
