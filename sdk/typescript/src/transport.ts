import { CrossLabApiError, CrossLabConnectionError, CrossLabError } from "./errors.js";
import type { SignInResponse } from "./types.js";

export interface CrossLabOptions {
  /** The address people open the dashboard at. Default: the environment variable CROSSLAB_URL. */
  baseUrl?: string;
  /** An API key (`clk_…`). Default: CROSSLAB_API_KEY. Without one, sign in with `auth.signIn`. */
  apiKey?: string;
  /** The organization to act in, for people who belong to several. Default: CROSSLAB_ORGANIZATION. */
  organizationId?: string;
  /** Longest time for one request, in milliseconds. Uploads and downloads use their own signal. Default: 100 000. */
  timeoutMs?: number;
  /** How often a read is repeated after "too many requests", "unavailable" or a broken connection. Changes never are. Default: 3. */
  maxRetries?: number;
  /** Replaces the global fetch, for example to use a proxy or a private certificate authority. */
  fetch?: typeof fetch;
}

/** Every operation accepts a signal that cancels it. */
export interface CallOptions {
  signal?: AbortSignal;
}

export type QueryValues = Record<string, string | number | boolean | Date | null | undefined>;

interface Request extends CallOptions {
  method?: string;
  query?: QueryValues | undefined;
  json?: unknown;
  body?: NonNullable<RequestInit["body"]>;
  anonymous?: boolean;
  noTimeout?: boolean;
}

const repeatable = new Set([429, 502, 503]);

/** Waits, and stops waiting when the signal is aborted. */
export function delay(ms: number, signal?: AbortSignal): Promise<void> {
  return new Promise((resolve, reject) => {
    if (signal?.aborted) return reject(signal.reason);
    const stop = () => { clearTimeout(timer); reject(signal!.reason); };
    const timer = setTimeout(() => { signal?.removeEventListener("abort", stop); resolve(); }, ms);
    signal?.addEventListener("abort", stop, { once: true });
  });
}

/** Sends requests: credentials, retries, sign-in renewal and errors are handled here for every operation. */
export class Transport {
  readonly #baseUrl: string;
  // Private fields do not show up when the client is logged or serialized.
  readonly #apiKey: string | undefined;
  readonly #fetch: typeof fetch;
  readonly #timeoutMs: number;
  readonly #maxRetries: number;
  #signIn: SignInResponse | undefined;
  #renewal: Promise<void> | undefined;
  organizationId: string | undefined;
  onRenewed: ((signIn: SignInResponse) => void) | undefined;

  constructor(options: CrossLabOptions) {
    const baseUrl = options.baseUrl ?? process.env["CROSSLAB_URL"];
    if (!baseUrl) throw new CrossLabError("Give baseUrl or set CROSSLAB_URL to the address of CrossLab.");
    const url = URL.canParse(baseUrl) ? new URL(baseUrl) : undefined;
    if (!url || !/^https?:$/.test(url.protocol)) throw new CrossLabError("baseUrl must be the http or https address of CrossLab.");
    if (url.username || url.password) throw new CrossLabError("baseUrl must not contain credentials. Use apiKey.");
    this.#baseUrl = (url.origin + url.pathname).replace(/\/+$/, "");
    this.#apiKey = (options.apiKey ?? process.env["CROSSLAB_API_KEY"])?.trim() || undefined;
    this.organizationId = options.organizationId ?? (process.env["CROSSLAB_ORGANIZATION"] || undefined);
    this.#timeoutMs = options.timeoutMs ?? 100_000;
    this.#maxRetries = options.maxRetries ?? 3;
    this.#fetch = options.fetch ?? fetch;
  }

  get signIn(): SignInResponse | undefined {
    return this.#signIn;
  }

  set signIn(value: SignInResponse | undefined) {
    this.#signIn = value;
  }

  async json<T>(path: string, request: Request = {}): Promise<T> {
    const response = await this.send(path, request);
    if (response.status === 204) return undefined as T;
    try {
      return await response.json() as T;
    } catch (error) {
      throw new CrossLabError("The answer is not from the CrossLab API. Check the address, and any proxy in front of it.", { cause: error });
    }
  }

  async send(path: string, request: Request = {}): Promise<Response> {
    const canRepeat = (request.method ?? "GET") === "GET";
    let renewed = false;
    for (let attempt = 0; ; attempt++) {
      const credential = this.#signIn;
      let response: Response;
      try {
        response = await this.#once(path, request);
      } catch (error) {
        if (!(error instanceof CrossLabConnectionError) || !canRepeat || attempt >= this.#maxRetries) throw error;
        await delay(500 * 2 ** attempt, request.signal);
        continue;
      }

      if (response.status === 401 && credential && !this.#apiKey && !renewed && !request.anonymous && !(request.body instanceof ReadableStream)) {
        renewed = true;
        await response.body?.cancel();
        await this.#renew(credential);
        continue;
      }

      if (canRepeat && attempt < this.#maxRetries && repeatable.has(response.status)) {
        const wait = retryAfter(response);
        await response.body?.cancel();
        await delay(wait === undefined ? 500 * 2 ** attempt : wait * 1000, request.signal);
        continue;
      }

      if (!response.ok) throw await problem(response);
      return response;
    }
  }

  async #once(path: string, request: Request): Promise<Response> {
    const headers = new Headers();
    if (!request.anonymous) {
      const token = this.#apiKey ?? this.#signIn?.accessToken;
      if (token) headers.set("Authorization", `Bearer ${token}`);
      if (this.organizationId) headers.set("X-CrossLab-Organization", this.organizationId);
    }
    if (request.json !== undefined) headers.set("Content-Type", "application/json");
    else if (request.body !== undefined && !(request.body instanceof FormData)) headers.set("Content-Type", "application/octet-stream");

    const url = new URL(`${this.#baseUrl}/api/v1/${path}`);
    for (const [name, value] of Object.entries(request.query ?? {})) {
      if (value !== undefined && value !== null && value !== "") url.searchParams.set(name, value instanceof Date ? value.toISOString() : String(value));
    }

    const limit = request.noTimeout ? undefined : AbortSignal.timeout(this.#timeoutMs);
    const signals = [limit, request.signal].filter((s) => s !== undefined);
    const init: RequestInit & { duplex?: "half" } = {
      method: request.method ?? "GET",
      headers,
      // Credentials must not follow a redirect to another host.
      redirect: "error",
      body: request.json === undefined ? request.body ?? null : JSON.stringify(request.json),
    };
    if (signals.length > 0) init.signal = AbortSignal.any(signals);
    if (request.body instanceof ReadableStream) init.duplex = "half";
    try {
      return await this.#fetch(url, init);
    } catch (error) {
      if (request.signal?.aborted) throw error;
      if (limit?.aborted) throw new CrossLabConnectionError(`CrossLab did not answer within ${this.#timeoutMs / 1000} seconds.`, { cause: error });
      const reason = error instanceof Error ? (error.cause instanceof Error ? error.cause.message : error.message) : String(error);
      throw new CrossLabConnectionError(`CrossLab at ${url.origin} could not be reached: ${reason}`, { cause: error });
    }
  }

  /** A refresh token works once, so parallel requests share one renewal. */
  async #renew(stale: SignInResponse): Promise<void> {
    if (this.#signIn !== stale) return;
    this.#renewal ??= (async () => {
      try {
        this.#signIn = await this.json<SignInResponse>("auth/refresh", {
          method: "POST", query: { tokens: true }, json: { refreshToken: stale.refreshToken }, anonymous: true,
        });
        this.onRenewed?.(this.#signIn);
      } finally {
        this.#renewal = undefined;
      }
    })();
    await this.#renewal;
  }
}

function retryAfter(response: Response): number | undefined {
  const seconds = Number(response.headers.get("Retry-After") ?? NaN);
  return Number.isFinite(seconds) && seconds >= 0 ? Math.min(seconds, 60) : undefined;
}

async function problem(response: Response): Promise<CrossLabApiError> {
  let message: string | undefined;
  let traceId: string | undefined;
  let errors: Record<string, string[]> = {};
  try {
    const body = await response.json() as { detail?: unknown; title?: unknown; traceId?: unknown; errors?: unknown };
    if (body && typeof body === "object") {
      message = [body.detail, body.title].find((t): t is string => typeof t === "string" && t !== "");
      traceId = typeof body.traceId === "string" ? body.traceId : undefined;
      if (body.errors && typeof body.errors === "object") {
        errors = body.errors as Record<string, string[]>;
        message = Object.values(errors).flat().join(" ") || message;
      }
    }
  } catch {
    // Not from CrossLab, for example the error page of a proxy. The status still says what happened.
  }
  return CrossLabApiError.from({
    status: response.status, message: message ?? `CrossLab answered with status ${response.status}.`, errors, traceId, retryAfterSeconds: retryAfter(response),
  });
}
