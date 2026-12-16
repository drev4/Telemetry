import { describe, expect, it } from 'vitest';
import { formatAgo, formatDateTime, formatDuration, formatValue, isStale, signalLabel, signalUnit } from './format';

describe('units by suffix', () => {
  it.each([
    ['rpm', 'rpm'], ['temp_engine_c', '°C'], ['battery_v', 'V'], ['speed_kmh', 'km/h'],
    ['accel_x_g', 'g'], ['alt_m', 'm'], ['susp_fl_mm', 'mm'], ['unknown', ''],
  ])('%s -> %s', (s, u) => expect(signalUnit(s)).toBe(u));
  it('labels', () => {
    expect(signalLabel('temp_engine_c')).toBe('temp engine');
    expect(signalLabel('rpm')).toBe('rpm');
  });
  it('formats values', () => {
    expect(formatValue('rpm', 4210.4)).toBe('4210 rpm');
    expect(formatValue('battery_v', 12.46)).toBe('12.5 V');
    expect(formatValue('battery_v', null)).toBe('—');
    expect(formatValue('battery_v', NaN)).toBe('—');
  });
});

describe('time', () => {
  it('formats durations', () => {
    expect(formatDuration(42_000)).toBe('42 s');
    expect(formatDuration(125_000)).toBe('2 min 05 s');
    expect(formatDuration(3_900_000)).toBe('1 h 05 min');
  });
  it('shows epoch ms UTC in the given zone', () => {
    expect(formatDateTime(Date.UTC(2026, 0, 1, 12, 30), 'UTC')).toContain('12:30');
    expect(formatDateTime(Date.UTC(2026, 0, 1, 12, 30), 'Asia/Tokyo')).toContain('21:30');
  });
  it('relative time and staleness', () => {
    expect(formatAgo(0, 30_000)).toBe('hace 30 s');
    expect(formatAgo(0, 7_200_000)).toBe('hace 2 h');
    expect(isStale(null, 0, 5000)).toBe(true);
    expect(isStale(1000, 5000, 5000)).toBe(false);
    expect(isStale(1000, 6001, 5000)).toBe(true);
  });
});
