import { HttpErrorResponse } from '@angular/common/http';
import { catchError, from, Observable, switchMap, throwError } from 'rxjs';

/**
 * A download is requested with responseType "blob", so when the call fails the server's JSON explanation arrives as a Blob
 * too, and the usual error handling cannot read it. This turns such a failure back into an HttpErrorResponse with the parsed
 * body, so a refused export reports "narrow the filters" rather than an unexplained error.
 */
export function unwrapBlobErrors<T>() {
  return (source: Observable<T>): Observable<T> =>
    source.pipe(
      catchError((error: unknown) => {
        if (!(error instanceof HttpErrorResponse) || !(error.error instanceof Blob)) {
          return throwError(() => error);
        }

        return from(error.error.text()).pipe(
          switchMap((text) =>
            throwError(
              () =>
                new HttpErrorResponse({
                  error: parseJson(text),
                  headers: error.headers,
                  status: error.status,
                  statusText: error.statusText,
                  url: error.url ?? undefined,
                }),
            ),
          ),
        );
      }),
    );
}

function parseJson(text: string): unknown {
  try {
    return JSON.parse(text);
  } catch {
    return text;
  }
}
