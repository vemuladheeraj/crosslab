import type { Session } from "./types.js";

/** Anything that goes wrong when talking to CrossLab. Messages never contain keys, tokens or session addresses. */
export class CrossLabError extends Error {
  constructor(message: string, options?: ErrorOptions) {
    super(message, options);
    this.name = new.target.name;
  }
}

/** CrossLab could not be reached, or did not answer in time. */
export class CrossLabConnectionError extends CrossLabError {}

/** A session ended before it could be used, or was not ready in time. */
export class CrossLabSessionError extends CrossLabError {
  constructor(message: string, readonly session: Session) {
    super(message);
  }
}

export interface ApiProblem {
  status: number;
  message: string;
  errors: Record<string, string[]>;
  traceId?: string | undefined;
  retryAfterSeconds?: number | undefined;
}

/** CrossLab answered with an error. */
export class CrossLabApiError extends CrossLabError {
  readonly status: number;
  /** What is wrong with each field of the request. Empty unless the status is 400. */
  readonly errors: Record<string, string[]>;
  /** Finds the request in the server's log. */
  readonly traceId: string | undefined;

  constructor(problem: ApiProblem) {
    super(problem.message);
    this.status = problem.status;
    this.errors = problem.errors;
    this.traceId = problem.traceId;
  }

  static from(problem: ApiProblem): CrossLabApiError {
    const types: Record<number, new (p: ApiProblem) => CrossLabApiError> = {
      400: CrossLabValidationError, 401: CrossLabAuthenticationError, 403: CrossLabPermissionError,
      404: CrossLabNotFoundError, 409: CrossLabConflictError, 429: CrossLabRateLimitError,
    };
    return new (types[problem.status] ?? CrossLabApiError)(problem);
  }
}

/** The request is not valid; see `errors`. */
export class CrossLabValidationError extends CrossLabApiError {}
/** The key is wrong, revoked or expired, or the sign-in has ended. */
export class CrossLabAuthenticationError extends CrossLabApiError {}
/** The credential is valid but lacks the permission or scope. */
export class CrossLabPermissionError extends CrossLabApiError {}
/** It does not exist, or this credential may not see it. */
export class CrossLabNotFoundError extends CrossLabApiError {}
/** The current state does not allow the change. */
export class CrossLabConflictError extends CrossLabApiError {}

/** Too many requests, or a limit on sessions is reached. */
export class CrossLabRateLimitError extends CrossLabApiError {
  readonly retryAfterSeconds: number | undefined;

  constructor(problem: ApiProblem) {
    super(problem);
    this.retryAfterSeconds = problem.retryAfterSeconds;
  }
}
