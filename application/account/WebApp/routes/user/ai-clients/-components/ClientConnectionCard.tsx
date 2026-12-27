import { Trans } from "@lingui/react/macro";
import { Button } from "@repo/ui/components/Button";
import { Item, ItemActions, ItemContent, ItemDescription, ItemMedia, ItemTitle } from "@repo/ui/components/Item";
import { useFormatDate } from "@repo/ui/hooks/useSmartDate";
import { BotIcon } from "lucide-react";

import type { components } from "@/shared/lib/api/client";

import { SmartDate } from "@/shared/components/SmartDate";

export type ClientConnectionInfo = components["schemas"]["ClientConnectionInfo"];

export function ClientConnectionCard({
  connection,
  isDisconnecting,
  isDisconnectDisabled,
  onDisconnect
}: Readonly<{
  connection: ClientConnectionInfo;
  isDisconnecting: boolean;
  isDisconnectDisabled: boolean;
  onDisconnect: (connection: ClientConnectionInfo) => void;
}>) {
  const formatDate = useFormatDate();

  return (
    <div className="rounded-xl border border-border p-6">
      <div className="flex flex-col gap-5">
        <Item className="p-0">
          <ItemMedia className="size-12 rounded-lg bg-muted">
            <BotIcon className="size-6 text-muted-foreground" />
          </ItemMedia>
          <ItemContent>
            <ItemTitle className="font-medium">{connection.clientName}</ItemTitle>
            <ItemDescription>
              {connection.isVerified ? <Trans>Verified</Trans> : <Trans>Not verified</Trans>}
            </ItemDescription>
          </ItemContent>
          <ItemActions>
            <Button
              variant="secondary"
              onClick={() => onDisconnect(connection)}
              disabled={isDisconnectDisabled}
              className="shrink-0"
            >
              {isDisconnecting ? <Trans>Disconnecting...</Trans> : <Trans>Disconnect</Trans>}
            </Button>
          </ItemActions>
        </Item>

        <div className="grid grid-cols-1 gap-3 text-sm md:flex md:justify-between">
          <div className="flex justify-between md:flex-col md:gap-1">
            <span className="text-muted-foreground">
              <Trans>Returns to</Trans>
            </span>
            <span>{connection.redirectHostnames.join(", ")}</span>
          </div>
          <div className="flex justify-between md:flex-col md:gap-1">
            <span className="text-muted-foreground">
              <Trans>Access</Trans>
            </span>
            <span>
              <Trans>Acts on your behalf in this account</Trans>
            </span>
          </div>
          <div className="flex justify-between md:flex-col md:gap-1">
            <span className="text-muted-foreground">
              <Trans>Last used</Trans>
            </span>
            <span>
              <SmartDate date={connection.lastUsedAt} />
            </span>
          </div>
          <div className="flex justify-between md:flex-col md:gap-1">
            <span className="text-muted-foreground">
              <Trans>Connected</Trans>
            </span>
            <span>{formatDate(connection.connectedAt, true)}</span>
          </div>
        </div>
      </div>
    </div>
  );
}
