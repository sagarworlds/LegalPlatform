import { Pipe, PipeTransform } from '@angular/core';

/** Shortens an identifier for display ("3fa85f64-5717-..." becomes "3fa85f64"). */
@Pipe({ name: 'shortId', standalone: true })
export class ShortIdPipe implements PipeTransform {
  transform(value: string | null | undefined, length = 8): string {
    return value ? value.substring(0, length) : '';
  }
}
