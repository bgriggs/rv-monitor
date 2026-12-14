import { describe, expect, it } from 'vitest';
import { EMPTY, atTime, barWidth, gallons, hm, ms, num, relative, signedAmps, temp } from './format';

describe('format', () => {
  it('renders a missing reading as an em dash rather than a zero', () => {
    // The whole dashboard rests on this: a device that has not reported must never look like it read 0.
    expect(num(null)).toBe(EMPTY);
    expect(num(undefined)).toBe(EMPTY);
    expect(num(Number.NaN)).toBe(EMPTY);
    expect(temp(null)).toBe(EMPTY);
    expect(gallons(null)).toBe(EMPTY);
    expect(signedAmps(null)).toBe(EMPTY);
  });

  it('does not render a negative zero', () => {
    // The shunt's disconnected starter input reads -0.01 V, and "-0.0 V" looks like a fault.
    expect(num(-0.01, 1)).toBe('0.0');
    expect(num(-0.0004, 2)).toBe('0.00');
    expect(num(-0.06, 1)).toBe('-0.1');
  });

  it('keeps the design’s decimal places', () => {
    expect(temp(72.54)).toBe('72.5');
    expect(gallons(0.107)).toBe('0.11');
    expect(num(78.24, 1)).toBe('78.2');
  });

  it('signs a current so charging and discharging read differently', () => {
    expect(signedAmps(0.4)).toBe('+0.4');
    expect(signedAmps(-12.5)).toBe('-12.5');
  });

  it('formats run times and countdowns', () => {
    expect(hm(0)).toBe('0 m');
    expect(hm(600)).toBe('10 m');
    expect(hm(4320)).toBe('1 h 12 m');
    expect(hm(null)).toBe(EMPTY);
    expect(ms(150)).toBe('2:30');
    expect(ms(9)).toBe('0:09');
  });

  it('shows Mountain Time, 12-hour', () => {
    // 13:30 UTC is 7:30 AM in Denver on a September morning.
    expect(atTime('2026-09-16T13:30:00Z')).toBe('7:30 AM');
    expect(atTime(null)).toBe(EMPTY);
  });

  it('words recent and imminent times relatively', () => {
    const now = Date.parse('2026-09-16T12:00:00Z');
    expect(relative('2026-09-16T11:59:57Z', now)).toBe('just now');
    expect(relative('2026-09-16T11:59:30Z', now)).toBe('30 s ago');
    expect(relative('2026-09-16T11:56:00Z', now)).toBe('4 min ago');
    expect(relative('2026-09-16T09:50:00Z', now)).toBe('2 h 10 m ago');
    expect(relative('2026-09-16T12:12:00Z', now)).toBe('in 12 min');
    expect(relative('2026-09-15T12:00:00Z', now)).toBe('1 d ago');
    expect(relative('2026-09-13T08:30:00Z', now)).toBe('3 d 3 h ago');
    expect(relative('2026-09-18T14:00:00Z', now)).toBe('in 2 d 2 h');
    expect(relative(null, now)).toBe(EMPTY);
  });

  it('keeps a sliver of gauge visible at zero and clamps above 100', () => {
    expect(barWidth(0)).toBe('2%');
    expect(barWidth(62)).toBe('62%');
    expect(barWidth(140)).toBe('100%');
    expect(barWidth(null)).toBe('0%');
  });
});
