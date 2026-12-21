import { Injectable } from '@angular/core';

/** Hands a blob to the browser as a file download. Injectable so tests can observe downloads instead of triggering them. */
@Injectable({ providedIn: 'root' })
export class FileDownloader {
  save(blob: Blob, fileName: string): void {
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = fileName;
    link.click();
    URL.revokeObjectURL(url);
  }
}
