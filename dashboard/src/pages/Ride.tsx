import { useMemo, useState } from 'react';
import type { AlignedData } from 'uplot';
import uPlot from 'uplot';
import { Link, useParams } from 'react-router-dom';
import { useEvents, useSession, useTelemetry, useTrack, type Series } from '../api';
import { RideMap } from '../components/RideMap';
import { SyncedChart, type ChartSeries } from '../components/SyncedChart';
import { colorScale, valueRange } from '../lib/color';
import { formatClock, formatDateTime, formatDuration, formatValue, signalLabel, signalUnit } from '../lib/format';
import { normalizeTrack, trackValues } from '../lib/track';
import { useCursorSync } from '../lib/useCursorSync';

// Contract signals grouped by physical quantity (unit); titles are presentation only.
// shortcut: fixed list misses throttle/wheel/suspension signals, take them from the profile or an endpoint when those sensors exist
const SIGNALS = ['rpm', 'speed_kmh', 'temp_engine_c', 'temp_oil_c', 'temp_egt_c', 'battery_v', 'accel_x_g', 'accel_y_g', 'accel_z_g'];
const TITLES: Record<string, string> = { rpm: 'Régimen', 'km/h': 'Velocidad', '°C': 'Temperaturas', V: 'Batería', g: 'Fuerzas G' };

interface Group { title: string; series: ChartSeries[]; data: AlignedData }

function groupSeries(all: Series[]): Group[] {
  const byUnit = new Map<string, Series[]>();
  for (const s of all) if (s.t.length) byUnit.set(signalUnit(s.signal), [...(byUnit.get(signalUnit(s.signal)) ?? []), s]);
  return [...byUnit].map(([unit, list]) => ({
    title: `${TITLES[unit] ?? unit} (${unit})`,
    series: list.map((s) => ({ label: signalLabel(s.signal), unit })),
    // uPlot.join aligns series with different timestamps onto one x axis
    data: uPlot.join(list.map((s) => [s.t.map((t) => t / 1000), s.avg] as AlignedData)),
  }));
}

export function Ride() {
  const { id = '' } = useParams();
  const session = useSession(id);
  const track = useTrack(id);
  const events = useEvents(id);
  const tel = useTelemetry(id, SIGNALS);
  const [colorBy, setColorBy] = useState<'speed_kmh' | 'rpm'>('speed_kmh');

  const tk = useMemo(() => normalizeTrack(track.data ?? { t: [], lat: [], lon: [], speed_kmh: [] }), [track.data]);
  const cursor = useCursorSync(tk.t);
  const rpm = tel.data?.find((s) => s.signal === 'rpm');
  const values = useMemo(() => trackValues(tk, rpm, colorBy), [tk, rpm, colorBy]);
  const [min, max] = useMemo(() => valueRange(values), [values]);
  const groups = useMemo(() => groupSeries(tel.data ?? []), [tel.data]);
  const evs = useMemo(() => events.data ?? [], [events.data]);
  const s = session.data;

  if (session.isError) return <p role="alert">Salida no encontrada. <Link to="/sessions">Volver</Link></p>;

  return (
    <>
      <h1>{s ? formatDateTime(s.startedAt) : 'Salida'}</h1>
      {s && (
        <p className="muted">
          {s.endedAt ? formatDuration(s.endedAt - s.startedAt) : 'en curso'}
          {s.distanceKm !== null && ` · ${s.distanceKm.toFixed(1)} km`}
          {' · '}{formatValue('temp_engine_c', s.maxTempEngineC)} máx.
        </p>
      )}
      <div className="toolbar">
        <label>Colorear por{' '}
          <select value={colorBy} onChange={(e) => setColorBy(e.target.value as 'speed_kmh' | 'rpm')}>
            <option value="speed_kmh">Velocidad</option>
            <option value="rpm">RPM</option>
          </select>
        </label>
        <span className="legend" aria-label="Escala de color">
          {formatValue(colorBy, min)} <i className="ramp" style={{ background: `linear-gradient(90deg, ${colorScale(0, 0, 1)}, ${colorScale(0.33, 0, 1)}, ${colorScale(0.66, 0, 1)}, ${colorScale(1, 0, 1)})` }} /> {formatValue(colorBy, max)}
        </span>
        <output className="muted">
          {cursor.time !== null && formatClock(cursor.time)}
        </output>
      </div>
      {track.isSuccess && tk.t.length === 0 ? <p className="muted">Sin GPS en esta salida.</p> : <RideMap track={tk} values={values} cursorIndex={cursor.index} onPick={cursor.fromMap} />}
      {track.isError && <p role="alert">No se pudo cargar el recorrido.</p>}
      {tel.isError && <p role="alert">No se pudieron cargar las gráficas.</p>}
      {groups.map((g) => (
        <SyncedChart key={g.title} title={g.title} series={g.series} data={g.data} events={evs}
          cursorTime={cursor.time} cursorSource={cursor.source} onCursor={cursor.fromChart} />
      ))}
      {evs.length > 0 && (
        <section>
          <h2>Eventos</h2>
          <ul className="plain">
            {evs.map((e) => (
              <li key={e.id}><strong>[{e.severity}]</strong> {e.type} <span className="muted">{formatClock(e.ts)}</span></li>
            ))}
          </ul>
        </section>
      )}
    </>
  );
}
