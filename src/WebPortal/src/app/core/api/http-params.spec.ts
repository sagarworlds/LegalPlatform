import { queryParams } from './http-params';

describe('queryParams', () => {
  it('includes the values that were given, as strings', () => {
    const params = queryParams({ q: 'contract', from: 20, mine: true });

    expect(params.get('q')).toBe('contract');
    expect(params.get('from')).toBe('20');
    expect(params.get('mine')).toBe('true');
  });

  it('keeps zero and false, which are real values', () => {
    const params = queryParams({ from: 0, mine: false });

    expect(params.get('from')).toBe('0');
    expect(params.get('mine')).toBe('false');
  });

  it('leaves out undefined, null and empty values so the server defaults apply', () => {
    const params = queryParams({ a: undefined, b: null, c: '' });

    expect(params.keys()).toEqual([]);
  });
});
