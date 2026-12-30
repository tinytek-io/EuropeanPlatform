import type { FetchResult, HttpMethod, InitArguments, OperationOf, PathsWithMethod, RequestInitOf } from "./types";

/**
 * A small typed fetch client for an API described by generated `paths`. It builds the request from the URL
 * template, the parameters and the body, runs it through the registered middleware, and parses the answer.
 * All typing comes from the `Paths` type argument; nothing of the API is known at runtime.
 */

type MaybePromise<T> = T | Promise<T>;

export type MiddlewareRequestContext = { request: Request; schemaPath: string };
export type MiddlewareResponseContext = MiddlewareRequestContext & { response: Response };
export type MiddlewareErrorContext = MiddlewareRequestContext & { error: unknown };

/**
 * Hooks around every call. `onRequest` may replace the request, `onResponse` may replace the response, and
 * `onRequestError` sees a request that failed before its response was fully read, and may answer with a response of
 * its own. Throwing from any of them fails the call.
 */
export type Middleware = {
  onRequest?: (context: MiddlewareRequestContext) => MaybePromise<Request | undefined | void>;
  onResponse?: (context: MiddlewareResponseContext) => MaybePromise<Response | undefined | void>;
  onRequestError?: (context: MiddlewareErrorContext) => MaybePromise<Response | undefined | void>;
};

type UntypedInit = {
  params?: {
    path?: Record<string, unknown>;
    query?: Record<string, unknown>;
    header?: Record<string, unknown>;
  };
  body?: unknown;
  headers?: Record<string, string>;
  signal?: AbortSignal;
};

type MethodFunction<Paths, Method extends HttpMethod> = <Path extends PathsWithMethod<Paths, Method>>(
  path: Path,
  ...init: InitArguments<RequestInitOf<OperationOf<Paths, Path, Method>>>
) => Promise<FetchResult<OperationOf<Paths, Path, Method>>>;

export type FetchClient<Paths> = {
  GET: MethodFunction<Paths, "get">;
  PUT: MethodFunction<Paths, "put">;
  POST: MethodFunction<Paths, "post">;
  DELETE: MethodFunction<Paths, "delete">;
  PATCH: MethodFunction<Paths, "patch">;
  HEAD: MethodFunction<Paths, "head">;
  OPTIONS: MethodFunction<Paths, "options">;
  /** Registers middleware. Requests pass through in the order registered, responses in the reverse order. */
  use: (...middleware: Middleware[]) => void;
};

export function createFetchClient<Paths>(options: { baseUrl: string }): FetchClient<Paths> {
  const middlewares: Middleware[] = [];
  const baseUrl = options.baseUrl.replace(/\/$/, "");

  async function send(method: string, schemaPath: string, init: UntypedInit = {}) {
    const headers = new Headers(init.headers);
    for (const [name, value] of Object.entries(init.params?.header ?? {})) {
      if (value !== undefined && value !== null) headers.set(name, String(value));
    }

    const body = serializeBody(init.body);
    if (body instanceof FormData) {
      // The runtime writes the content type of form data itself, as only it knows the boundary between the parts.
      headers.delete("Content-Type");
    } else if (typeof body === "string" && !headers.has("Content-Type")) {
      headers.set("Content-Type", "application/json");
    }

    const url = baseUrl + buildPath(schemaPath, init.params?.path) + buildQuery(init.params?.query);
    let request = new Request(url, { method, headers, body, signal: init.signal });

    request = await inOrder(middlewares, request, (middleware, current) =>
      middleware.onRequest?.({ request: current, schemaPath })
    );

    const responders = [...middlewares].reverse();
    const respond = (answer: Response) =>
      inOrder(responders, answer, (middleware, current) =>
        middleware.onResponse?.({ request, schemaPath, response: current })
      );
    // A failure of the connection, whether before the answer arrives or while its body is read, goes to the error
    // hooks. The first one that answers with a response ends the failure, and that response is handled like any
    // other answer. Without one the call fails with the error.
    const recover = async (error: unknown) => {
      const recovered = await inOrder<Response | undefined>(
        responders,
        undefined,
        (middleware, current) => current ?? middleware.onRequestError?.({ request, schemaPath, error })
      );
      if (recovered === undefined) throw error;
      return respond(recovered);
    };

    let response = await fetch(request).then(respond, recover);
    let text: string;
    try {
      text = await response.text();
    } catch (error) {
      response = await recover(error);
      text = await response.text();
    }

    const content = parseContent(response, text);
    return response.ok ? { data: content, response } : { error: content, response };
  }

  const call = (method: string) => (path: string, init?: UntypedInit) => send(method, path, init);

  return {
    GET: call("GET"),
    PUT: call("PUT"),
    POST: call("POST"),
    DELETE: call("DELETE"),
    PATCH: call("PATCH"),
    HEAD: call("HEAD"),
    OPTIONS: call("OPTIONS"),
    use: (...middleware: Middleware[]) => {
      middlewares.push(...middleware);
    }
  } as FetchClient<Paths>;
}

// Middleware runs one after the other, each seeing what the one before it returned.
function inOrder<T>(
  middlewares: Middleware[],
  initial: T,
  run: (middleware: Middleware, current: T) => MaybePromise<T | undefined | void>
): Promise<T> {
  return middlewares.reduce<Promise<T>>(async (pending, middleware) => {
    const current = await pending;
    return (await run(middleware, current)) ?? current;
  }, Promise.resolve(initial));
}

// A body that holds a file is an upload and is sent as multipart form data, as is form data itself. A body that is
// a file is sent as it is. Any other body is sent as JSON.
function serializeBody(body: unknown): FormData | Blob | string | undefined {
  if (body === undefined || body instanceof FormData || body instanceof Blob) return body;
  if (typeof body !== "object" || body === null) return JSON.stringify(body);
  const fields = Object.entries(body).map(([name, value]) => [name, Array.isArray(value) ? value : [value]] as const);
  if (!fields.some(([, items]) => items.some((item) => item instanceof Blob))) return JSON.stringify(body);

  // Empty fields are left out, a list is sent as one part per item, and what is not a file is sent as text.
  const formData = new FormData();
  for (const [name, items] of fields) {
    for (const item of items) {
      if (item !== undefined && item !== null) formData.append(name, item instanceof Blob ? item : String(item));
    }
  }
  return formData;
}

// "/users/{id}" with { id: "usr_1" } becomes "/users/usr_1".
function buildPath(schemaPath: string, pathParameters: Record<string, unknown> = {}): string {
  return schemaPath.replace(/\{([^}]+)\}/g, (_placeholder, name: string) => {
    const value = pathParameters[name];
    if (value === undefined || value === null) {
      throw new Error(`The path parameter '${name}' of '${schemaPath}' has no value.`);
    }
    return encodeURIComponent(String(value));
  });
}

// Empty values are left out, and a list is sent as one entry per item, which is how the APIs bind lists.
function buildQuery(queryParameters: Record<string, unknown> = {}): string {
  const search = new URLSearchParams();
  for (const [name, value] of Object.entries(queryParameters)) {
    if (value === undefined || value === null) continue;
    for (const item of Array.isArray(value) ? value : [value]) {
      if (item !== undefined && item !== null) search.append(name, String(item));
    }
  }
  const query = search.toString();
  return query === "" ? "" : `?${query}`;
}

// An answer without a body (204, or an empty 200) is undefined, and plain text is returned as it is. A failed answer
// that is not JSON is returned as text, as a proxy or gateway may have written it. Any other successful answer must
// be JSON: anything else (the HTML of a fallback page, say) is not the data the types promise, so it fails the call.
function parseContent(response: Response, text: string): unknown {
  if (response.status === 204 || text === "") return undefined;
  const mediaType = response.headers.get("Content-Type")?.split(";")[0].trim().toLowerCase();
  if (mediaType === "text/plain") return text;
  try {
    return JSON.parse(text);
  } catch {
    if (response.ok) throw new Error(`The answer from '${response.url}' is not JSON.`);
    return text;
  }
}
