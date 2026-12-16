import { useQuery } from '@tanstack/react-query';
import type { RawTrack } from './lib/track';

export interface Device { id: string; vehicle: string; model: string | null; year: number | null }
export interface DeviceStatus {
  device: string; vehicle: string; online: boolean | null; fw: string | null; ts: number | null;
  session: string | null; lastSeenAt: number | null;
}
export interface Session {
  id: string; device: string; vehicle: string; startedAt: number; endedAt: number | null;
  distanceKm: number | null; engineHours: number | null; maxTempEngineC: number | null;
  maxTempEgtC: number | null; impacts: number | null; source: string;
}
export interface RideEvent {
  id?: number; ts: number; type: string; severity: string; value: number | null;
  detail: unknown; acknowledgedAt?: number | null; session?: string;
}
export interface Maintenance { name: string; intervalHours: number | null; lastDoneAt: number | null; lastDoneEngineHours: number | null }
export interface Series { signal: string; resolution: string; t: number[]; avg: number[]; min: number[]; max: number[] }

export async function getJson<T>(path: string): Promise<T> {
  const r = await fetch(path);
  if (!r.ok) throw new Error(`${r.status} ${path}`);
  return r.json() as Promise<T>;
}

export const useDevices = () => useQuery({ queryKey: ['devices'], queryFn: () => getJson<Device[]>('/api/devices') });
export const useStatus = (d: string) =>
  useQuery({ queryKey: ['status', d], queryFn: () => getJson<DeviceStatus>(`/api/devices/${encodeURIComponent(d)}/status`), refetchInterval: 15000 });
export const useAlerts = (d: string) =>
  useQuery({ queryKey: ['alerts', d], queryFn: () => getJson<RideEvent[]>(`/api/devices/${encodeURIComponent(d)}/alerts`), refetchInterval: 30000 });
export const useMaintenance = (d: string) =>
  useQuery({ queryKey: ['maintenance', d], queryFn: () => getJson<Maintenance[]>(`/api/devices/${encodeURIComponent(d)}/maintenance`) });
export const useLastSession = (d: string) =>
  useQuery({
    queryKey: ['sessions', d, 'last'],
    queryFn: async () => (await getJson<{ items: Session[] }>(`/api/sessions?device=${encodeURIComponent(d)}&limit=1`)).items[0] ?? null,
  });
export const useSession = (id: string) => useQuery({ queryKey: ['session', id], queryFn: () => getJson<Session>(`/api/sessions/${encodeURIComponent(id)}`) });
export const useTrack = (id: string) =>
  useQuery({ queryKey: ['track', id], queryFn: () => getJson<RawTrack>(`/api/sessions/${encodeURIComponent(id)}/track?maxPoints=2000`) });
export const useEvents = (id: string) =>
  useQuery({ queryKey: ['events', id], queryFn: () => getJson<RideEvent[]>(`/api/sessions/${encodeURIComponent(id)}/events`) });
export const useTelemetry = (id: string | undefined, signals: string[], maxPoints = 2000) =>
  useQuery({
    queryKey: ['telemetry', id, signals, maxPoints],
    enabled: !!id,
    queryFn: () => getJson<Series[]>(`/api/sessions/${encodeURIComponent(id!)}/telemetry?signals=${signals.join(',')}&maxPoints=${maxPoints}`),
  });
