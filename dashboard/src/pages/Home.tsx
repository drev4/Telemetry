import { Link } from 'react-router-dom';
import { useAlerts, useLastSession, useMaintenance, useStatus, useTelemetry } from '../api';
import { useDevice, deviceName } from '../device';
import { formatAgo, formatDateTime, formatDuration, formatValue } from '../lib/format';
import { hasLiveData, useLive } from '../live';

export function Home() {
  const { device } = useDevice();
  if (!device) return <p>Sin dispositivos registrados.</p>;
  return <HomeFor id={device.id} />;
}

function HomeFor({ id }: { id: string }) {
  const { device } = useDevice();
  const live = useLive();
  const status = useStatus(id);
  const last = useLastSession(id);
  const alerts = useAlerts(id);
  const maintenance = useMaintenance(id);
  const lastBattery = useTelemetry(last.data?.id, ['battery_v'], 10);

  const online = live.online ?? status.data?.online ?? null;
  const series = lastBattery.data?.[0];
  const battery = hasLiveData(live) && live.values.battery_v !== undefined ? live.values.battery_v : series?.avg.at(-1);
  const s = last.data;

  return (
    <>
      <h1>{device ? deviceName(device) : id}</h1>
      <div className="cards">
        <section className="card">
          <h2>Estado</h2>
          <p className="big">
            <span className={`dot ${online ? 'ok' : 'off'}`} aria-hidden="true" />
            {online === null ? 'Desconocido' : online ? 'En línea' : 'Sin conexión'}
          </p>
          {status.data?.lastSeenAt && <p className="muted">Último mensaje {formatAgo(status.data.lastSeenAt, live.now)}</p>}
        </section>
        <section className="card">
          <h2>Batería</h2>
          <p className="big">{formatValue('battery_v', battery)}</p>
          <p className="muted">{hasLiveData(live) ? 'en vivo' : 'última salida'}</p>
        </section>
        <section className="card">
          <h2>Última salida</h2>
          {s ? (
            <>
              <p className="big"><Link to={`/sessions/${s.id}`}>{formatDateTime(s.startedAt)}</Link></p>
              <p className="muted">
                {s.endedAt ? formatDuration(s.endedAt - s.startedAt) : 'en curso'}
                {s.distanceKm !== null && ` · ${s.distanceKm.toFixed(1)} km`}
              </p>
            </>
          ) : <p className="muted">Sin salidas.</p>}
        </section>
        <section className="card">
          <h2>Alertas abiertas</h2>
          <p className="big">{alerts.data?.length ?? '—'}</p>
          <ul className="plain">
            {alerts.data?.slice(0, 5).map((a) => (
              <li key={a.id}><strong>[{a.severity}]</strong> {a.type} <span className="muted">{formatDateTime(a.ts)}</span></li>
            ))}
          </ul>
        </section>
        <section className="card wide">
          <h2>Mantenimiento</h2>
          {maintenance.data?.length ? (
            <ul className="plain">
              {maintenance.data.map((m) => (
                <li key={m.name}>
                  <strong>{m.name}</strong>:{' '}
                  {m.intervalHours === null ? 'sin intervalo en el perfil' : `cada ${m.intervalHours} h de motor`}
                  <span className="muted">
                    {m.lastDoneAt ? ` · último ${formatDateTime(m.lastDoneAt)}` : ' · sin registro'}
                    {m.lastDoneEngineHours !== null && ` (${m.lastDoneEngineHours} h)`}
                  </span>
                </li>
              ))}
            </ul>
          ) : <p className="muted">Sin tareas de mantenimiento.</p>}
        </section>
      </div>
    </>
  );
}
