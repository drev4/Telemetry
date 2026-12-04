// Units and labels come from the SI suffix of the signal name (see data-contract "Signals and units").
const UNITS: [suffix: string, unit: string][] = [
  ['_kmh', 'km/h'],
  ['_c', '°C'],
  ['_v', 'V'],
  ['_g', 'g'],
  ['_deg', '°'],
  ['_pct', '%'],
  ['_mm', 'mm'],
  ['_m', 'm'],
  ['_bpm', 'bpm'],
];

export function signalUnit(signal: string): string {
  if (signal === 'rpm') return 'rpm';
  return UNITS.find(([s]) => signal.endsWith(s))?.[1] ?? '';
}

export function signalLabel(signal: string): string {
  const base = UNITS.find(([s]) => signal.endsWith(s)) ? signal.slice(0, signal.lastIndexOf('_')) : signal;
  return base.replace(/_/g, ' ');
}

export function formatValue(signal: string, value: number | null | undefined): string {
  if (value === null || value === undefined || !Number.isFinite(value)) return '—';
  const unit = signalUnit(signal);
  const n = signal === 'rpm' ? value.toFixed(0) : value.toFixed(1);
  return unit ? `${n} ${unit}` : n;
}

export function formatDuration(ms: number): string {
  const s = Math.max(0, Math.round(ms / 1000));
  const [h, m, sec] = [Math.floor(s / 3600), Math.floor((s % 3600) / 60), s % 60];
  if (h > 0) return `${h} h ${String(m).padStart(2, '0')} min`;
  if (m > 0) return `${m} min ${String(sec).padStart(2, '0')} s`;
  return `${sec} s`;
}

/** Epoch ms (UTC) shown in local time; `timeZone` only overrides it for tests. */
export function formatDateTime(ms: number, timeZone?: string): string {
  return new Intl.DateTimeFormat('es-ES', { dateStyle: 'medium', timeStyle: 'short', timeZone }).format(new Date(ms));
}

export function formatClock(ms: number, timeZone?: string): string {
  return new Intl.DateTimeFormat('es-ES', { timeStyle: 'medium', timeZone }).format(new Date(ms));
}

export function formatAgo(ms: number, now: number): string {
  const s = Math.max(0, Math.round((now - ms) / 1000));
  if (s < 60) return `hace ${s} s`;
  if (s < 3600) return `hace ${Math.floor(s / 60)} min`;
  if (s < 86400) return `hace ${Math.floor(s / 3600)} h`;
  return `hace ${Math.floor(s / 86400)} d`;
}

export const isStale = (lastAt: number | null, now: number, thresholdMs: number) => lastAt === null || now - lastAt > thresholdMs;
