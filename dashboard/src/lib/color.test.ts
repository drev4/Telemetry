import { describe, expect, it } from 'vitest';
import { colorScale, NO_DATA_COLOR, valueRange } from './color';
import { normalizeTrack, trackValues } from './track';

describe('colorScale', () => {
  it('clamps, handles ends and missing data', () => {
    expect(colorScale(-5, 0, 10)).toBe(colorScale(0, 0, 10));
    expect(colorScale(50, 0, 10)).toBe(colorScale(10, 0, 10));
    expect(colorScale(0, 0, 10)).toBe('rgb(68, 1, 84)');
    expect(colorScale(NaN, 0, 10)).toBe(NO_DATA_COLOR);
    expect(colorScale(3, 5, 5)).toBe('rgb(68, 1, 84)');
  });
  it('valueRange ignores NaN', () => {
    expect(valueRange([NaN, 3, 1, 7])).toEqual([1, 7]);
    expect(valueRange([])).toEqual([0, 0]);
  });
});

describe('track', () => {
  const raw = { t: [1, 2, 3], lat: [1, null, 3], lon: [1, 2, 3], speed_kmh: [10, 20, null] };
  it('drops points without position and keeps missing speed as NaN', () => {
    const tk = normalizeTrack(raw);
    expect(tk.t).toEqual([1, 3]);
    expect(tk.speed).toEqual([10, NaN]);
  });
  it('colours by rpm using nearest neighbour onto track time', () => {
    const tk = normalizeTrack(raw);
    expect(trackValues(tk, { t: [0, 3], avg: [900, 5000] }, 'rpm')).toEqual([900, 5000]);
    expect(trackValues(tk, undefined, 'rpm')).toEqual([NaN, NaN]);
    expect(trackValues(tk, undefined, 'speed_kmh')).toEqual(tk.speed);
  });
});
