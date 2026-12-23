import { t } from "@lingui/core/macro";
import { Trans } from "@lingui/react/macro";
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogMedia,
  AlertDialogTitle
} from "@repo/ui/components/AlertDialog";
import { UnplugIcon } from "lucide-react";

export function DisconnectClientDialog({
  clientName,
  isOpen,
  onOpenChange,
  onDisconnect
}: Readonly<{
  clientName: string;
  isOpen: boolean;
  onOpenChange: (isOpen: boolean) => void;
  onDisconnect: () => void;
}>) {
  return (
    <AlertDialog open={isOpen} onOpenChange={onOpenChange} trackingTitle="Disconnect AI client">
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogMedia className="bg-destructive/10">
            <UnplugIcon className="text-destructive" />
          </AlertDialogMedia>
          <AlertDialogTitle>{t`Disconnect ${clientName}?`}</AlertDialogTitle>
          <AlertDialogDescription>
            <Trans>
              The client loses its access to this account at once. To use it again, you connect it again and allow
              access.
            </Trans>
          </AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel variant="secondary">
            <Trans>Cancel</Trans>
          </AlertDialogCancel>
          <AlertDialogAction variant="destructive" onClick={onDisconnect}>
            <Trans>Disconnect</Trans>
          </AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  );
}
