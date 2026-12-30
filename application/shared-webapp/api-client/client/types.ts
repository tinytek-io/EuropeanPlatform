/**
 * The types that turn the generated `paths` of an API into typed calls. Everything here is compile-time only.
 *
 * The generated shape they read: `paths[url][method]` is an operation with `parameters`, `requestBody` and
 * `responses`, and whatever an operation does not have is declared as an optional `never`.
 */

/** The methods the client can send. */
export type HttpMethod = "get" | "put" | "post" | "delete" | "patch" | "head" | "options";

type SuccessStatus = 200 | 201 | 202 | 203 | 204 | 205 | 206 | 207 | "2XX";

/** The keys of an object type that must be given. */
export type RequiredKeysOf<T> = { [K in keyof T]-?: object extends Pick<T, K> ? never : K }[keyof T];

/** The URLs of an API that can be called with the given method. An API without paths has none. */
export type PathsWithMethod<Paths, Method extends HttpMethod> = {
  [Path in keyof Paths]: [Paths[Path]] extends [never]
    ? never
    : Paths[Path] extends Record<Method, unknown>
      ? Path
      : never;
}[keyof Paths];

/** The operation behind a URL and a method. */
export type OperationOf<Paths, Path extends keyof Paths, Method extends HttpMethod> =
  Paths[Path] extends Record<Method, infer Operation> ? Operation : never;

// The body of whichever media type the operation declares. The APIs declare one per operation.
type ContentOf<Container> = Container extends { content: infer Content } ? Content[keyof Content] : undefined;

// The fields of an upload are given as an object or as form data. The client only sends an object as multipart when
// it holds a file, so the object must hold every single file of the form. A form that has none, or only lists of
// files, which may be empty, must be given as form data.
type FileFieldsOf<Fields> = {
  [Name in keyof Fields]-?: [Extract<Fields[Name], Blob>] extends [never] ? never : Name;
}[keyof Fields];

type BodyOf<RequestBody> = RequestBody extends { content: { "multipart/form-data": infer Fields } }
  ? [FileFieldsOf<Fields>] extends [never]
    ? FormData
    : (Omit<Fields, FileFieldsOf<Fields>> & { [Name in FileFieldsOf<Fields>]-?: NonNullable<Fields[Name]> }) | FormData
  : ContentOf<RequestBody>;

type ParametersOption<Operation> = Operation extends { parameters: infer Parameters }
  ? RequiredKeysOf<Parameters> extends never
    ? { params?: Parameters }
    : { params: Parameters }
  : { params?: never };

type BodyOption<Operation> = Operation extends { requestBody: infer RequestBody }
  ? { body: BodyOf<RequestBody> }
  : Operation extends { requestBody?: infer RequestBody }
    ? [RequestBody] extends [never | undefined]
      ? { body?: never }
      : { body?: BodyOf<Exclude<RequestBody, undefined>> }
    : { body?: never };

/** What a call to an operation is given: its parameters and its body, typed from the API. */
export type RequestInitOf<Operation> = ParametersOption<Operation> &
  BodyOption<Operation> & {
    headers?: Record<string, string>;
    signal?: AbortSignal;
  };

/** What an operation answers with when it succeeds. */
export type SuccessDataOf<Operation> = Operation extends { responses: infer Responses }
  ? ContentOf<Responses[keyof Responses & SuccessStatus]>
  : unknown;

/** The data of a query. TanStack Query does not accept undefined as data, so an answer without a body is null. */
export type QueryDataOf<Operation> =
  | Exclude<SuccessDataOf<Operation>, undefined>
  | (undefined extends SuccessDataOf<Operation> ? null : never);

/** What an operation answers with when it fails. */
export type ErrorDataOf<Operation> = Operation extends { responses: infer Responses }
  ? ContentOf<Responses[Exclude<keyof Responses, SuccessStatus>]>
  : unknown;

/** The result of a call: the data of a successful answer or the error of a failed one, never both. */
export type FetchResult<Operation> =
  | { data: SuccessDataOf<Operation>; error?: never; response: Response }
  | { data?: never; error: ErrorDataOf<Operation>; response: Response };

/** The arguments after the URL: the init may be left out when nothing in it is required. */
export type InitArguments<Init> = RequiredKeysOf<Init> extends never ? [init?: Init] : [init: Init];
