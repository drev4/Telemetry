import * as maplibregl from 'maplibre-gl';
import 'maplibre-gl/dist/maplibre-gl.css';
import workerUrl from 'maplibre-gl/dist/maplibre-gl-worker.mjs?url';
import { useEffect, useRef } from 'react';
import { colorScale, valueRange } from '../lib/color';
import { nearestPoint } from '../lib/nearest';
import type { Track } from '../lib/track';

// Single place to swap the base map provider (docs/adr/006-dashboard-serving.md).
export const MAP_STYLE_URL = 'https://tiles.openfreemap.org/styles/dark';

interface Props {
  track: Track;
  values: number[]; // one per track point, drives the colour
  cursorIndex: number | null;
  onPick: (index: number | null) => void;
}

const SOURCE = 'track';
// MapLibre looks for its worker next to its own module, which the Vite bundle moves; without it nothing renders
maplibregl.setWorkerUrl(workerUrl);

export function RideMap({ track, values, cursorIndex, onPick }: Props) {
  const host = useRef<HTMLDivElement>(null);
  const map = useRef<maplibregl.Map | null>(null);
  const marker = useRef<maplibregl.Marker | null>(null);
  const styleReady = useRef(false);
  const pick = useRef(onPick);
  useEffect(() => { pick.current = onPick; });
  const tr = useRef(track);
  useEffect(() => { tr.current = track; });

  useEffect(() => {
    if (!host.current) return;
    const m = new maplibregl.Map({ container: host.current, style: MAP_STYLE_URL, center: [0, 0], zoom: 1 });
    m.addControl(new maplibregl.NavigationControl({ showCompass: false }), 'top-right');
    m.on('load', () => { styleReady.current = true; });
    const hover = (e: maplibregl.MapMouseEvent) => {
      const i = nearestPoint(tr.current.lat, tr.current.lon, e.lngLat.lat, e.lngLat.lng);
      if (i < 0) return pick.current(null);
      const p = m.project([tr.current.lon[i], tr.current.lat[i]]);
      pick.current(Math.hypot(p.x - e.point.x, p.y - e.point.y) > 20 ? null : i);
    };
    m.on('mousemove', hover);
    m.on('click', hover); // touch: tap
    m.getCanvas().addEventListener('mouseleave', () => pick.current(null));
    map.current = m;
    return () => { m.remove(); map.current = null; marker.current = null; styleReady.current = false; };
  }, []);

  // coloured track: one short segment per pair of points
  useEffect(() => {
    const m = map.current;
    if (!m || track.t.length < 2) return;
    const [min, max] = valueRange(values);
    const data: import('geojson').FeatureCollection = {
      type: 'FeatureCollection',
      features: track.t.slice(1).map((_, k) => ({
        type: 'Feature',
        properties: { c: colorScale(values[k + 1], min, max) },
        geometry: { type: 'LineString', coordinates: [[track.lon[k], track.lat[k]], [track.lon[k + 1], track.lat[k + 1]]] },
      })),
    };
    const draw = () => {
      const src = m.getSource(SOURCE) as maplibregl.GeoJSONSource | undefined;
      if (src) return src.setData(data);
      m.addSource(SOURCE, { type: 'geojson', data });
      m.addLayer({ id: SOURCE, type: 'line', source: SOURCE, layout: { 'line-cap': 'round', 'line-join': 'round' }, paint: { 'line-color': ['get', 'c'], 'line-width': 5 } });
    };
    if (styleReady.current) draw();
    else m.once('load', draw);
  }, [track, values]);

  // frame the ride only when the track changes, not on colour-mode changes
  useEffect(() => {
    const m = map.current;
    if (!m || track.t.length < 2) return;
    const b = new maplibregl.LngLatBounds();
    track.t.forEach((_, i) => b.extend([track.lon[i], track.lat[i]]));
    m.fitBounds(b, { padding: 40, animate: false });
  }, [track]);

  useEffect(() => {
    const m = map.current;
    if (!m) return;
    if (cursorIndex === null || track.t[cursorIndex] === undefined) {
      marker.current?.remove();
      marker.current = null;
      return;
    }
    const lngLat: [number, number] = [track.lon[cursorIndex], track.lat[cursorIndex]];
    if (!marker.current) {
      const el = document.createElement('div');
      el.className = 'map-marker';
      marker.current = new maplibregl.Marker({ element: el }).setLngLat(lngLat).addTo(m);
    } else marker.current.setLngLat(lngLat);
  }, [cursorIndex, track]);

  return <div ref={host} className="map" role="img" aria-label="Mapa del recorrido" />;
}
