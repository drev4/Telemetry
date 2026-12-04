import uPlot, { type AlignedData, type Options } from 'uplot';
import 'uplot/dist/uPlot.min.css';
import { useEffect, useRef } from 'react';
import type { RideEvent } from '../api';
import type { CursorSource } from '../lib/useCursorSync';

export const SYNC_KEY = 'ride';
const COLORS = ['#38bdf8', '#fb923c', '#a3e635', '#f472b6', '#facc15'];

export interface ChartSeries { label: string; unit: string }
interface Props {
  title: string;
  series: ChartSeries[];
  data: AlignedData; // x in epoch seconds
  events: RideEvent[];
  cursorTime: number | null; // epoch ms
  cursorSource: CursorSource;
  onCursor: (ms: number | null) => void;
}

/** Vertical dashed lines with the event type as text (not colour alone). */
const eventsPlugin = (events: RideEvent[]): uPlot.Plugin => ({
  hooks: {
    draw: (u) => {
      const { ctx, bbox } = u;
      ctx.save();
      ctx.strokeStyle = '#f87171';
      ctx.fillStyle = '#fecaca';
      ctx.font = `${12 * devicePixelRatio}px sans-serif`;
      ctx.setLineDash([6 * devicePixelRatio, 4 * devicePixelRatio]);
      for (const e of events) {
        const x = Math.round(u.valToPos(e.ts / 1000, 'x', true));
        if (x < bbox.left || x > bbox.left + bbox.width) continue;
        ctx.beginPath();
        ctx.moveTo(x, bbox.top);
        ctx.lineTo(x, bbox.top + bbox.height);
        ctx.stroke();
        ctx.fillText(`▲ ${e.type}`, x + 4, bbox.top + 12 * devicePixelRatio);
      }
      ctx.restore();
    },
  },
});

export function SyncedChart({ title, series, data, events, cursorTime, cursorSource, onCursor }: Props) {
  const host = useRef<HTMLDivElement>(null);
  const chart = useRef<uPlot | null>(null);
  const cb = useRef(onCursor);
  useEffect(() => { cb.current = onCursor; });

  useEffect(() => {
    const el = host.current;
    if (!el) return;
    let hovering = false; // synced peers also fire setCursor: only the chart under the pointer reports
    const opts: Options = {
      width: el.clientWidth || 600,
      height: 180,
      cursor: { sync: { key: SYNC_KEY } },
      legend: { show: true },
      scales: { x: { time: true } },
      axes: [
        { stroke: '#9ca3af', grid: { stroke: '#1f2937' } },
        { stroke: '#9ca3af', grid: { stroke: '#1f2937' }, size: 56 },
      ],
      series: [
        {},
        ...series.map((s, i) => ({
          label: `${s.label} (${s.unit})`,
          stroke: COLORS[i % COLORS.length],
          width: 1.5,
          spanGaps: true,
          points: { show: false },
        })),
      ],
      plugins: [eventsPlugin(events)],
      hooks: {
        ready: [(u) => {
          u.over.addEventListener('pointerenter', () => (hovering = true));
          u.over.addEventListener('pointerleave', () => { hovering = false; cb.current(null); });
        }],
        setCursor: [(u) => {
          if (!hovering) return;
          const i = u.cursor.idx;
          cb.current(i == null ? null : (u.data[0][i] as number) * 1000);
        }],
      },
    };
    const u = new uPlot(opts, data, el);
    chart.current = u;
    const ro = new ResizeObserver(() => u.setSize({ width: el.clientWidth, height: 180 }));
    ro.observe(el);
    return () => { ro.disconnect(); u.destroy(); chart.current = null; };
  }, [series, data, events]);

  // the map moved the cursor: follow it
  useEffect(() => {
    const u = chart.current;
    if (!u || cursorSource !== 'map') return;
    if (cursorTime === null) u.setCursor({ left: -10, top: -10 });
    else u.setCursor({ left: u.valToPos(cursorTime / 1000, 'x'), top: 1 });
  }, [cursorTime, cursorSource]);

  return (
    <figure className="chart">
      <figcaption>{title}</figcaption>
      <div ref={host} />
    </figure>
  );
}
