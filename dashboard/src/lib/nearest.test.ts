import { describe, expect, it } from 'vitest';
import { nearestIndex, nearestPoint, nearestValues } from './nearest';

describe('nearestIndex', () => {
  const a = [10, 20, 40];
  it('handles empty, edges, exact and midpoints', () => {
    expect(nearestIndex([], 5)).toBe(-1);
    expect(nearestIndex(a, 0)).toBe(0);
    expect(nearestIndex(a, 100)).toBe(2);
    expect(nearestIndex(a, 20)).toBe(1);
    expect(nearestIndex(a, 29)).toBe(1);
    expect(nearestIndex(a, 31)).toBe(2);
  });
});

describe('nearestValues', () => {
  it('maps source samples onto the target timeline', () => {
    expect(nearestValues([0, 1000], [100, 200], [100, 400, 600, 1200])).toEqual([100, 100, 200, 200]);
    expect(nearestValues([], [], [1])).toEqual([NaN]);
  });
});

describe('nearestPoint', () => {
  it('finds the closest point on the map', () => {
    expect(nearestPoint([0, 0, 0], [0, 1, 2], 0.1, 1.2)).toBe(1);
    expect(nearestPoint([], [], 0, 0)).toBe(-1);
  });
});
