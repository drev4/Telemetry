import { act, renderHook } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { useCursorSync } from './useCursorSync';

const t = [1000, 2000, 3000];

describe('useCursorSync', () => {
  it('chart time moves the shared index and reports the chart as source', () => {
    const { result } = renderHook(() => useCursorSync(t));
    act(() => result.current.fromChart(2100));
    expect(result.current).toMatchObject({ index: 1, source: 'chart', time: 2000 });
  });
  it('map index moves the time and reports the map as source', () => {
    const { result } = renderHook(() => useCursorSync(t));
    act(() => result.current.fromMap(2));
    expect(result.current).toMatchObject({ index: 2, source: 'map', time: 3000 });
  });
  it('null clears the cursor', () => {
    const { result } = renderHook(() => useCursorSync(t));
    act(() => result.current.fromChart(1000));
    act(() => result.current.fromChart(null));
    expect(result.current.index).toBeNull();
    expect(result.current.time).toBeNull();
  });
  it('an empty track yields no cursor', () => {
    const { result } = renderHook(() => useCursorSync([]));
    act(() => result.current.fromChart(5));
    expect(result.current.index).toBeNull();
  });
});
