/**
 * Type-safe wrapper for file uploads to handle the disconnect between
 * generated API types (which show a file as string) and runtime requirements (which need FormData)
 */
export type FileUploadMutation = {
  mutateAsync: (params: { body: FormData }) => Promise<unknown>;
};
