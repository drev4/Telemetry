import { nearestValues } from './nearest';

export interface RawTrack {
  t: number[];
  lat: (number | null)[];
  lon: (number | null)[];
  speed_kmh: (number | null)[];
}
export interface Track {
  t: number[];
  lat: number[];
  lon: number[];
  speed: number[];
}

/** Drops points without position; a missing speed becomes NaN (drawn as "no data"). */
export function normalizeTrack(raw: RawTrack): Track {
  const out: Track = { t: [], lat: [], lon: [], speed: [] };
  raw.t.forEach((t, i) => {
    const [la, lo] = [raw.lat[i], raw.lon[i]];
    if (la === null || lo === null || la === undefined || lo === undefined) return;
    out.t.push(t);
    out.lat.push(la);
    out.lon.push(lo);
    out.speed.push(raw.speed_kmh[i] ?? NaN);
  });
  return out;
}

export const trackValues = (track: Track, rpm: { t: number[]; avg: number[] } | undefined, by: 'speed_kmh' | 'rpm') =>
  by === 'speed_kmh' ? track.speed : rpm ? nearestValues(rpm.t, rpm.avg, track.t) : track.t.map(() => NaN);
