import { HttpErrorResponse } from '@angular/common/http';
import { ProblemDetails } from './models';

/**
 * Turns a failed call into one sentence for the user. The services answer with RFC 7807 problem details (validation and
 * authorization failures), a bare list of Identity errors, or a { message } object; all are understood here.
 */
export function describeHttpError(error: unknown, fallback = 'Something went wrong. Please try again.'): string {
  if (!(error instanceof HttpErrorResponse)) {
    return error instanceof Error && error.message ? error.message : fallback;
  }

  const body = error.error as unknown;
  const problem = (body && typeof body === 'object' ? body : {}) as ProblemDetails & { message?: string };
  const detail = firstNonEmpty(problem.detail, problem.message, problem.title);

  switch (error.status) {
    case 0:
      return 'Cannot reach the server. Check that the platform is running and try again.';
    case 400:
    case 422:
      return validationMessage(body, problem) ?? detail ?? 'The request was not valid.';
    case 401:
      return 'Your session has expired. Please sign in again.';
    case 403:
      return detail ?? 'You do not have permission to do that.';
    case 404:
      return detail ?? 'That could not be found.';
    case 409:
      return detail ?? 'That conflicts with the current state. Reload and try again.';
    case 413:
      return detail ?? 'That is too large to send.';
    case 429:
      return 'Too many requests. Please wait a moment and try again.';
    case 503:
      return detail ?? 'The service is temporarily unavailable. Please try again shortly.';
    default:
      return error.status >= 500
        ? `The server hit an unexpected error.${problem.traceId ? ` Reference: ${problem.traceId}.` : ''}`
        : (detail ?? fallback);
  }
}

function validationMessage(body: unknown, problem: ProblemDetails): string | null {
  if (problem.errors && Object.keys(problem.errors).length > 0) {
    return Object.entries(problem.errors)
      .map(([field, messages]) => `${field}: ${messages.join(' ')}`)
      .join(' ');
  }

  // IdentityService answers a rejected password with a plain array of { code, description }.
  if (Array.isArray(body)) {
    const descriptions = body
      .map((item) => (item && typeof item === 'object' ? (item as { description?: string }).description : undefined))
      .filter((text): text is string => !!text);
    return descriptions.length > 0 ? descriptions.join(' ') : null;
  }

  return null;
}

function firstNonEmpty(...values: (string | undefined)[]): string | undefined {
  return values.find((value) => !!value && value.trim().length > 0);
}
