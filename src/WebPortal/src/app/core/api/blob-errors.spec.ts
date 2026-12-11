import { HttpErrorResponse } from '@angular/common/http';
import { firstValueFrom, of, throwError } from 'rxjs';
import { unwrapBlobErrors } from './blob-errors';

const blobFailure = (status: number, body: string) =>
  throwError(() => new HttpErrorResponse({ status, statusText: 'x', error: new Blob([body], { type: 'application/json' }), url: 'http://gw/x' }));

async function failureOf(source: ReturnType<typeof blobFailure>): Promise<HttpErrorResponse> {
  try {
    await firstValueFrom(source.pipe(unwrapBlobErrors()));
  } catch (error) {
    return error as HttpErrorResponse;
  }
  throw new Error('Expected the source to fail.');
}

describe('unwrapBlobErrors', () => {
  it('passes successful values through', async () => {
    expect(await firstValueFrom(of(42).pipe(unwrapBlobErrors()))).toBe(42);
  });

  it('turns a Blob error body back into the parsed JSON, keeping the status', async () => {
    const error = await failureOf(blobFailure(400, JSON.stringify({ title: 'Too many records', detail: 'Narrow the filters.' })));

    expect(error.status).toBe(400);
    expect(error.error).toEqual({ title: 'Too many records', detail: 'Narrow the filters.' });
  });

  it('keeps the text when the body is not JSON', async () => {
    const error = await failureOf(blobFailure(502, '<html>Bad gateway</html>'));

    expect(error.status).toBe(502);
    expect(error.error).toBe('<html>Bad gateway</html>');
  });

  it('rethrows errors that are not blob responses unchanged', async () => {
    const original = new HttpErrorResponse({ status: 0, statusText: 'Unknown Error', error: new ProgressEvent('error') });
    const thrown = await firstValueFrom(throwError(() => original).pipe(unwrapBlobErrors())).catch((e) => e);

    expect(thrown).toBe(original);
  });

  it('rethrows other kinds of error unchanged', async () => {
    const original = new Error('boom');
    const thrown = await firstValueFrom(throwError(() => original).pipe(unwrapBlobErrors())).catch((e) => e);

    expect(thrown).toBe(original);
  });
});
