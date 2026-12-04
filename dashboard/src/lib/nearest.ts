/** Index of the element of a sorted array closest to x; -1 if empty. */
export function nearestIndex(arr: ArrayLike<number>, x: number): number {
  if (arr.length === 0) return -1;
  let lo = 0;
  let hi = arr.length - 1;
  while (lo < hi) {
    const mid = (lo + hi) >> 1;
    if (arr[mid] < x) lo = mid + 1;
    else hi = mid;
  }
  return lo > 0 && x - arr[lo - 1] <= arr[lo] - x ? lo - 1 : lo;
}

/** Resamples (srcT, srcV) onto targetT taking the nearest source sample (nearest neighbour). */
export function nearestValues(srcT: ArrayLike<number>, srcV: ArrayLike<number>, targetT: ArrayLike<number>): number[] {
  return Array.from(targetT, (t) => {
    const i = nearestIndex(srcT, t);
    return i < 0 ? NaN : srcV[i];
  });
}

/** Index of the track point closest to a map position (equirectangular, good enough at ride scale). */
export function nearestPoint(lat: ArrayLike<number>, lon: ArrayLike<number>, pLat: number, pLon: number): number {
  const k = Math.cos((pLat * Math.PI) / 180);
  let best = -1;
  let bestD = Infinity;
  for (let i = 0; i < lat.length; i++) {
    const d = (lat[i] - pLat) ** 2 + ((lon[i] - pLon) * k) ** 2;
    if (d < bestD) {
      bestD = d;
      best = i;
    }
  }
  return best;
}
