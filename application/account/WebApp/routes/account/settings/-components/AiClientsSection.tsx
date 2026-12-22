import { t } from "@lingui/core/macro";
import { Trans } from "@lingui/react/macro";
import { trackInteraction } from "@repo/infrastructure/telemetry/TelemetryProvider";
import { Separator } from "@repo/ui/components/Separator";
import { Skeleton } from "@repo/ui/components/Skeleton";
import { Switch } from "@repo/ui/components/Switch";
import { toast } from "sonner";

import { api, type Schemas } from "@/shared/lib/api/client";

type AiClientProvider = Schemas["AiClientProviderResponse"];

function getProviderName(provider: AiClientProvider) {
  return provider.group === "Other" ? t`Other AI clients` : provider.name;
}

function getGroupDescription(group: AiClientProvider["group"]) {
  switch (group) {
    case "Assistant":
      return t`Verified by its own web address. Each user allows it once.`;
    case "DeveloperTool":
      return t`Runs on the user's own computer. Each user allows it every time it connects.`;
    default:
      return t`Clients that have not proven who they are. Each user allows them every time they connect.`;
  }
}

export function AiClientsSection() {
  const { data, isLoading, isFetching } = api.useQuery("get", "/api/account/authorization-server/providers");

  const updateMutation = api.useMutation("put", "/api/account/authorization-server/providers", {
    onSuccess: () => {
      toast.success(t`AI clients updated successfully`, {
        description: t`It takes up to 5 minutes for changes to reach connected clients.`
      });
    }
  });

  if (isLoading) {
    return <AiClientsSkeleton />;
  }

  const providers = data?.providers ?? [];
  const isNothingAllowed = providers.every((provider) => !provider.isAllowed);

  const handleToggle = (key: string, checked: boolean) => {
    trackInteraction(
      "Account settings",
      "interaction",
      `Change AI client ${key} to "${checked ? "allowed" : "not allowed"}"`
    );
    const allowedProviders = providers
      .filter((provider) => (provider.key === key ? checked : provider.isAllowed))
      .map((provider) => provider.key);
    updateMutation.mutate({ body: { allowedProviders } });
  };

  return (
    <div className="mt-12 flex flex-col gap-4">
      <h3>
        <Trans>AI clients</Trans>
      </h3>
      <Separator />
      <div className="text-sm text-muted-foreground">
        {isNothingAllowed ? (
          <Trans>No AI client can connect to your account yet. Choose which ones your users may connect.</Trans>
        ) : (
          <Trans>Choose which AI clients your users may connect to your account.</Trans>
        )}
      </div>
      <div className="flex flex-col gap-2">
        {providers.map((provider) => (
          <div key={provider.key} className="flex items-center justify-between gap-4 rounded-lg border p-4">
            <div className="flex flex-col gap-1">
              <span className="text-sm font-medium">{getProviderName(provider)}</span>
              <span className="text-sm text-muted-foreground">{getGroupDescription(provider.group)}</span>
            </div>
            <Switch
              checked={provider.isAllowed}
              onCheckedChange={(checked) => handleToggle(provider.key, checked)}
              disabled={updateMutation.isPending || isFetching}
              aria-label={getProviderName(provider)}
            />
          </div>
        ))}
      </div>
    </div>
  );
}

function AiClientsSkeleton() {
  return (
    <div className="mt-12 flex flex-col gap-4">
      <Skeleton className="h-6 w-24" />
      <Separator />
      <Skeleton className="h-4 w-64" />
      <div className="flex flex-col gap-2">
        <Skeleton className="h-[4.5rem] w-full rounded-lg" />
        <Skeleton className="h-[4.5rem] w-full rounded-lg" />
      </div>
    </div>
  );
}
