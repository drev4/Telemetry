import { HubConnectionBuilder, type HubConnection } from '@microsoft/signalr';
import { createContext, useContext, useEffect, useState, type ReactNode } from 'react';
import type { RideEvent } from './api';
import { isStale } from './lib/format';
import { useDevice } from './device';

export const STALE_AFTER_MS = 5000;

interface Live {
  connected: boolean;
  online: boolean | null;
  values: Record<string, number>;
  lastTelemetryAt: number | null;
  events: RideEvent[];
  now: number;
}
const empty: Live = { connected: false, online: null, values: {}, lastTelemetryAt: null, events: [], now: Date.now() };
const LiveContext = createContext<Live>(empty);
export const useLive = () => useContext(LiveContext);
export const hasLiveData = (l: Live) => !isStale(l.lastTelemetryAt, l.now, STALE_AFTER_MS);

export function LiveProvider({ children }: { children: ReactNode }) {
  const { device } = useDevice();
  const id = device?.id;
  const [state, setState] = useState<Live>(empty);

  useEffect(() => {
    if (!id) return;
    const patch = (p: Partial<Live> | ((s: Live) => Partial<Live>)) =>
      setState((s) => ({ ...s, ...(typeof p === 'function' ? p(s) : p) }));
    patch({ ...empty, now: Date.now() });
    const conn: HubConnection = new HubConnectionBuilder().withUrl('/hubs/live').withAutomaticReconnect().build();
    const subscribe = () => conn.invoke('Subscribe', id).then(() => patch({ connected: true }), () => patch({ connected: false }));
    conn.on('telemetry', (m: { ts: number; values: Record<string, number> }) =>
      patch((s) => ({ values: { ...s.values, ...m.values }, lastTelemetryAt: Date.now() })),
    );
    conn.on('event', (e: RideEvent) => patch((s) => ({ events: [e, ...s.events].slice(0, 20) })));
    conn.on('status', (m: { online: boolean }) => patch({ online: m.online }));
    conn.onreconnecting(() => patch({ connected: false }));
    conn.onreconnected(() => void subscribe());
    // automatic reconnect only covers drops after a successful start, so retry the start (and after it gives up)
    let stopped = false;
    let retry: ReturnType<typeof setTimeout> | undefined;
    const start = () =>
      conn.start().then(subscribe, () => {
        patch({ connected: false });
        if (!stopped) retry = setTimeout(start, 5000);
      });
    conn.onclose(() => {
      patch({ connected: false });
      if (!stopped) retry = setTimeout(start, 5000);
    });
    void start();
    const tick = setInterval(() => patch({ now: Date.now() }), 1000);
    return () => {
      stopped = true;
      clearTimeout(retry);
      clearInterval(tick);
      void conn.stop();
    };
  }, [id]);

  return <LiveContext.Provider value={state}>{children}</LiveContext.Provider>;
}
