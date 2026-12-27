import { t } from "@lingui/core/macro";
import { Trans } from "@lingui/react/macro";
import { AppLayout } from "@repo/ui/components/AppLayout";
import { useQueryClient } from "@tanstack/react-query";
import { createFileRoute } from "@tanstack/react-router";
import { LoaderIcon } from "lucide-react";
import { useState } from "react";
import { toast } from "sonner";

import { api } from "@/shared/lib/api/client";

import { ClientConnectionCard, type ClientConnectionInfo } from "./-components/ClientConnectionCard";
import { DisconnectClientDialog } from "./-components/DisconnectClientDialog";

export const Route = createFileRoute("/user/ai-clients/")({
  staticData: { trackingTitle: "Connected AI clients" },
  component: ConnectedAiClientsPage
});

function ConnectedAiClientsPage() {
  const [selectedConnection, setSelectedConnection] = useState<ClientConnectionInfo | null>(null);
  const [isDisconnectDialogOpen, setIsDisconnectDialogOpen] = useState(false);
  const queryClient = useQueryClient();

  const { data, isLoading } = api.useQuery("get", "/api/account/authorization-server/connections", {});
  const connections = data?.connections ?? [];

  const disconnectMutation = api.useMutation("delete", "/api/account/authorization-server/connections/{id}", {
    onSuccess: () => {
      toast.success(t`AI client disconnected successfully`);
      queryClient.invalidateQueries({ queryKey: ["get", "/api/account/authorization-server/connections"] });
    },
    // Another client's dialog may have been opened while this one was being disconnected, so only its own selection is cleared.
    onSettled: (_data, _error, variables) =>
      setSelectedConnection((selected) => (selected?.id === variables.params.path.id ? null : selected))
  });

  const handleDisconnect = (connection: ClientConnectionInfo) => {
    setSelectedConnection(connection);
    setIsDisconnectDialogOpen(true);
  };

  const handleConfirmDisconnect = () => {
    if (selectedConnection) {
      setIsDisconnectDialogOpen(false);
      disconnectMutation.mutate({ params: { path: { id: selectedConnection.id } } });
    }
  };

  if (isLoading) {
    return (
      <AppLayout variant="center" maxWidth="64rem" title={t`Connected AI clients`}>
        <div className="flex flex-1 items-center justify-center py-12">
          <LoaderIcon className="size-8 animate-spin text-muted-foreground" />
        </div>
      </AppLayout>
    );
  }

  return (
    <>
      <AppLayout
        variant="center"
        maxWidth="64rem"
        balanceWidth="16rem"
        title={t`Connected AI clients`}
        subtitle={t`AI clients you have allowed to act on your behalf in this account. Disconnect any you no longer use or do not recognize.`}
      >
        <div className="flex flex-col gap-6 pt-8">
          {connections.map((connection) => (
            <ClientConnectionCard
              key={connection.id}
              connection={connection}
              isDisconnecting={
                disconnectMutation.isPending && disconnectMutation.variables.params.path.id === connection.id
              }
              // One disconnect at a time, so every button reflects the only request in flight.
              isDisconnectDisabled={disconnectMutation.isPending}
              onDisconnect={handleDisconnect}
            />
          ))}

          {data?.connections.length === 0 && (
            <span className="py-8 text-center text-muted-foreground">
              <Trans>You have not connected any AI clients to this account.</Trans>
            </span>
          )}
        </div>
      </AppLayout>

      <DisconnectClientDialog
        clientName={selectedConnection?.clientName ?? ""}
        isOpen={isDisconnectDialogOpen}
        onOpenChange={setIsDisconnectDialogOpen}
        onDisconnect={handleConfirmDisconnect}
      />
    </>
  );
}
