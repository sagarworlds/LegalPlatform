import { FileDownloader } from './file-downloader';

describe('FileDownloader', () => {
  it('offers the blob to the browser under the given file name, then releases it', () => {
    const clicked: { href: string; download: string }[] = [];
    spyOn(URL, 'createObjectURL').and.returnValue('blob:test');
    const revoke = spyOn(URL, 'revokeObjectURL');
    spyOn(HTMLAnchorElement.prototype, 'click').and.callFake(function (this: HTMLAnchorElement) {
      clicked.push({ href: this.href, download: this.download });
    });

    new FileDownloader().save(new Blob(['x']), 'contract.pdf');

    expect(clicked).toEqual([{ href: 'blob:test', download: 'contract.pdf' }]);
    expect(revoke).toHaveBeenCalledWith('blob:test');
  });
});
