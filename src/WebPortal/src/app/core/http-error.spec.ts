import { HttpErrorResponse } from '@angular/common/http';
import { describeHttpError } from './http-error';

const failure = (status: number, error: unknown = null) => new HttpErrorResponse({ status, error, statusText: 'x' });

describe('describeHttpError', () => {
  it('explains a missing connection', () => {
    expect(describeHttpError(failure(0))).toContain('Cannot reach the server');
  });

  it('says a 401 means the session expired', () => {
    expect(describeHttpError(failure(401))).toContain('session has expired');
  });

  it('uses the problem detail the server gave for a 403, and a plain sentence when there is none', () => {
    expect(describeHttpError(failure(403, { title: 'Not assigned to this step', detail: "Step 'Review' needs the 'Attorney' role." }))).toBe(
      "Step 'Review' needs the 'Attorney' role.",
    );
    expect(describeHttpError(failure(403))).toBe('You do not have permission to do that.');
  });

  it('lists the fields of a validation problem', () => {
    const message = describeHttpError(failure(400, { title: 'One or more validation errors occurred.', errors: { name: ['Name is required.'], steps: ['At least one step is required.'] } }));

    expect(message).toBe('name: Name is required. steps: At least one step is required.');
  });

  it('reads the { message } bodies the services return for simple rejections', () => {
    expect(describeHttpError(failure(400, { message: 'Case number CASE-1 is already in use.' }))).toBe('Case number CASE-1 is already in use.');
  });

  it('reads the list of errors Identity returns for a rejected password', () => {
    const message = describeHttpError(failure(400, [{ code: 'PasswordTooShort', description: 'Passwords must be at least 6 characters.' }]));

    expect(message).toBe('Passwords must be at least 6 characters.');
  });

  it('gives a reference for an unexpected server error, and never the raw body', () => {
    const message = describeHttpError(failure(500, { title: 'An unexpected error occurred', traceId: 'abc123', stack: 'secret' }));

    expect(message).toContain('abc123');
    expect(message).not.toContain('secret');
  });

  it('says that something is too large, in the server\'s words when it gave some', () => {
    expect(describeHttpError(failure(413, { detail: 'Files can be at most 25 MB.' }))).toBe('Files can be at most 25 MB.');
    expect(describeHttpError(failure(413, null))).toBe('That is too large to send.');
  });

  it('explains rate limiting and an unavailable service', () => {
    expect(describeHttpError(failure(429))).toContain('Too many requests');
    expect(describeHttpError(failure(503, { detail: 'Please try again shortly.' }))).toBe('Please try again shortly.');
  });

  it('copes with a string body and with errors that are not HTTP errors', () => {
    expect(describeHttpError(failure(400, 'plain text'))).toBe('The request was not valid.');
    expect(describeHttpError(new Error('boom'))).toBe('boom');
    expect(describeHttpError('???', 'fallback')).toBe('fallback');
  });
});
