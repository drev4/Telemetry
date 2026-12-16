// Perceptual-ish ramp (dark violet -> magenta -> orange -> yellow), readable on dark maps.
const STOPS: [number, number, number][] = [
  [68, 1, 84],
  [180, 54, 121],
  [241, 120, 60],
  [252, 231, 37],
];
export const NO_DATA_COLOR = '#6b7280';

export function colorScale(value: number, min: number, max: number): string {
  if (!Number.isFinite(value)) return NO_DATA_COLOR;
  const f = max > min ? Math.min(1, Math.max(0, (value - min) / (max - min))) : 0;
  const x = f * (STOPS.length - 1);
  const i = Math.min(STOPS.length - 2, Math.floor(x));
  const [a, b] = [STOPS[i], STOPS[i + 1]];
  const c = a.map((v, k) => Math.round(v + (b[k] - v) * (x - i)));
  return `rgb(${c[0]}, ${c[1]}, ${c[2]})`;
}

export function valueRange(values: ArrayLike<number>): [number, number] {
  let min = Infinity;
  let max = -Infinity;
  for (let i = 0; i < values.length; i++) {
    const v = values[i];
    if (Number.isFinite(v)) {
      min = Math.min(min, v);
      max = Math.max(max, v);
    }
  }
  return min === Infinity ? [0, 0] : [min, max];
}
