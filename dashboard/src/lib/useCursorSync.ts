import { useCallback, useState } from 'react';
import { nearestIndex } from './nearest';

export type CursorSource = 'map' | 'chart';

/**
 * Shared cursor over the track timeline. `source` says who moved it, so the other side
 * follows it and the mover does not fight its own pointer.
 */
export function useCursorSync(trackT: ArrayLike<number>) {
  const [state, setState] = useState<{ index: number | null; source: CursorSource }>({ index: null, source: 'chart' });

  /** A chart reports the time (epoch ms) under its pointer, or null when it leaves. */
  const fromChart = useCallback(
    (ms: number | null) => {
      const i = ms === null ? null : nearestIndex(trackT, ms);
      const index = i === -1 ? null : i;
      setState((s) => (s.index === index && s.source === 'chart' ? s : { index, source: 'chart' }));
    },
    [trackT],
  );
  /** The map reports the track index under its pointer, or null. */
  const fromMap = useCallback((index: number | null) => setState({ index, source: 'map' }), []);

  return {
    index: state.index,
    source: state.source,
    time: state.index === null ? null : trackT[state.index],
    fromChart,
    fromMap,
  };
}
