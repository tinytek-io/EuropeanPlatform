import { t } from "@lingui/core/macro";
import { Trans } from "@lingui/react/macro";
import { requireAuthentication } from "@repo/infrastructure/auth/routeGuards";
import { Alert, AlertDescription, AlertTitle } from "@repo/ui/components/Alert";
import { Button } from "@repo/ui/components/Button";
import { Logo } from "@repo/ui/components/Logo";
import { Skeleton } from "@repo/ui/components/Skeleton";
import { createFileRoute } from "@tanstack/react-router";
import { TriangleAlertIcon } from "lucide-react";

import ErrorPage from "@/federated-modules/errorPages/ErrorPage";
import { useSwitchTenant } from "@/shared/hooks/useSwitchTenant";
import { HorizontalHeroLayout } from "@/shared/layouts/HorizontalHeroLayout";
import { api } from "@/shared/lib/api/client";

import { TenantSelection } from "./-components/TenantSelection";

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

      {!consent.isVerified && (
        <Alert variant="warning">
          <TriangleAlertIcon />
          <AlertTitle>
            <Trans>This client has not proven who it is</Trans>
          </AlertTitle>
          <AlertDescription>
            <Trans>Anyone can give a client this name. Only allow it if you trust where you are sent afterwards.</Trans>
          </AlertDescription>
        </Alert>
      )}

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

      {!consent.isAllowed && (
        <Alert variant="warning">
          <TriangleAlertIcon />
          <AlertTitle>
            <Trans>This account does not allow {consent.clientName}</Trans>
          </AlertTitle>
          <AlertDescription>
            {consent.allowingTenantIds.length > 0 ? (
              <Trans>
                Choose an account that allows it, or ask an owner of this account to allow it in account settings.
              </Trans>
            ) : (
              <Trans>Ask an owner of this account to allow it in account settings, then connect again.</Trans>
            )}
          </AlertDescription>
        </Alert>
      )}

      <TenantSelection
        allowingTenantIds={consent.allowingTenantIds}
        isDisabled={isPending}
        onSwitchTenant={switchTenant}
      />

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
        disabled={isPending || !consent.isAllowed}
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
