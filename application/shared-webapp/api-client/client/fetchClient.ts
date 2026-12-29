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
 * `onRequestError` sees a request that failed before any response arrived. Throwing from any of them fails the call.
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

    const isFormData = init.body instanceof FormData;
    if (init.body !== undefined && !isFormData && !headers.has("Content-Type")) {
      headers.set("Content-Type", "application/json");
    }

    let request = new Request(baseUrl + buildPath(schemaPath, init.params?.path) + buildQuery(init.params?.query), {
      method,
      headers,
      // The browser sets the multipart boundary itself for form data.
      body: init.body === undefined ? undefined : isFormData ? (init.body as FormData) : JSON.stringify(init.body),
      signal: init.signal
    });

    request = await inOrder(middlewares, request, (middleware, current) =>
      middleware.onRequest?.({ request: current, schemaPath })
    );

    const responders = [...middlewares].reverse();
    let response: Response;
    try {
      response = await fetch(request);
    } catch (error) {
      const recovered = await inOrder<Response | undefined>(responders, undefined, (middleware) =>
        middleware.onRequestError?.({ request, schemaPath, error })
      );
      if (recovered === undefined) throw error;
      response = recovered;
    }

    response = await inOrder(responders, response, (middleware, current) =>
      middleware.onResponse?.({ request, schemaPath, response: current })
    );

    const content = await readContent(response);
    return response.ok ? { data: content, response } : { error: content, response };
  }

  const call = (method: string) => (path: string, init?: UntypedInit) => send(method, path, init);

  return {
    GET: call("GET"),
    PUT: call("PUT"),
    POST: call("POST"),
    DELETE: call("DELETE"),
    PATCH: call("PATCH"),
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

// "/users/{id}" with { id: "usr_1" } becomes "/users/usr_1".
function buildPath(schemaPath: string, pathParameters: Record<string, unknown> = {}): string {
  return schemaPath.replace(/\{([^}]+)\}/g, (placeholder, name: string) => {
    const value = pathParameters[name];
    return value === undefined || value === null ? placeholder : encodeURIComponent(String(value));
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

// An answer without a body (204, or an empty 200) is undefined. A failed answer that is not JSON is returned as
// text, as a proxy or gateway may have written it. A successful answer must be JSON: anything else (the HTML of a
// fallback page, say) is not the data the types promise, so it fails the call.
async function readContent(response: Response): Promise<unknown> {
  if (response.status === 204) return undefined;
  const text = await response.text();
  if (text === "") return undefined;
  try {
    return JSON.parse(text);
  } catch {
    if (response.ok) throw new Error(`The answer from '${response.url}' is not JSON.`);
    return text;
  }
}
