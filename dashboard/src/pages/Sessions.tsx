import { useInfiniteQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { getJson, type Session } from '../api';
import { useDevice } from '../device';
import { formatDateTime, formatDuration, formatValue } from '../lib/format';

const PAGE = 50;

export function Sessions() {
  const { device } = useDevice();
  const id = device?.id;
  const q = useInfiniteQuery({
    queryKey: ['sessions', id],
    enabled: !!id,
    initialPageParam: 0,
    queryFn: ({ pageParam }) =>
      getJson<{ total: number; items: Session[] }>(`/api/sessions?device=${encodeURIComponent(id!)}&limit=${PAGE}&offset=${pageParam}`),
    getNextPageParam: (last, all) => {
      const n = all.reduce((a, p) => a + p.items.length, 0);
      return n < last.total ? n : undefined;
    },
  });
  const items = q.data?.pages.flatMap((p) => p.items) ?? [];

  return (
    <>
      <h1>Salidas</h1>
      {q.isError && <p role="alert">No se pudo cargar la lista.</p>}
      {q.isSuccess && items.length === 0 && <p className="muted">Sin salidas.</p>}
      <ul className="list">
        {items.map((s) => (
          <li key={s.id}>
            <Link to={`/sessions/${s.id}`} className="row">
              <strong>{formatDateTime(s.startedAt)}</strong>
              <span>{s.endedAt ? formatDuration(s.endedAt - s.startedAt) : 'en curso'}</span>
              <span>{s.distanceKm === null ? '—' : `${s.distanceKm.toFixed(1)} km`}</span>
              <span>{formatValue('temp_engine_c', s.maxTempEngineC)} máx.</span>
              <span>{s.impacts ? `${s.impacts} impactos` : ''}</span>
            </Link>
          </li>
        ))}
      </ul>
      {q.hasNextPage && <button onClick={() => void q.fetchNextPage()} disabled={q.isFetchingNextPage}>Cargar más</button>}
    </>
  );
}
