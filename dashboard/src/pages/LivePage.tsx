import { deviceName, useDevice } from '../device';
import { formatAgo, formatClock, formatValue, signalLabel } from '../lib/format';
import { hasLiveData, useLive } from '../live';

// raw position as a card is useless at card precision and puts the location on screen
const POSITION = new Set(['lat', 'lon', 'heading_deg']);

export function LivePage() {
  const { device } = useDevice();
  const live = useLive();
  const active = hasLiveData(live);
  return (
    <>
      <h1>En vivo{device ? ` · ${deviceName(device)}` : ''}</h1>
      <p role="status" className={active ? 'ok-text' : 'muted'}>
        {active ? '● Recibiendo datos' : '○ Sin datos en vivo'}
        {!live.connected && ' (sin conexión con el servidor)'}
        {live.lastTelemetryAt && ` · último dato ${formatAgo(live.lastTelemetryAt, live.now)}`}
      </p>
      <div className="cards">
        {Object.entries(live.values).filter(([k]) => !POSITION.has(k)).sort(([a], [b]) => a.localeCompare(b)).map(([k, v]) => (
          <section className={`card${active ? '' : ' stale'}`} key={k}>
            <h2>{signalLabel(k)}</h2>
            <p className="big">{formatValue(k, v)}</p>
          </section>
        ))}
      </div>
      {live.events.length > 0 && (
        <>
          <h2>Eventos recientes</h2>
          <ul className="plain">
            {live.events.map((e, i) => <li key={i}><strong>[{e.severity}]</strong> {e.type} <span className="muted">{formatClock(e.ts)}</span></li>)}
          </ul>
        </>
      )}
    </>
  );
}
