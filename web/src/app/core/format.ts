/** Formatting rules from the design handoff: temperatures one decimal, gallons two, percentages one,
 *  volts one, Heat Level never a percentage, and times in Mountain Time, 12-hour with AM/PM. */

const MOUNTAIN = 'America/Denver';
export const EMPTY = '—';

const timeFormat = new Intl.DateTimeFormat('en-US', {
  timeZone: MOUNTAIN,
  hour: 'numeric',
  minute: '2-digit',
  hour12: true,
});

const dayTimeFormat = new Intl.DateTimeFormat('en-US', {
  timeZone: MOUNTAIN,
  month: 'short',
  day: 'numeric',
  hour: 'numeric',
  minute: '2-digit',
  hour12: true,
});

/** A number to fixed digits, or an em dash when the device did not report it. */
export function num(value: number | null | undefined, digits = 1): string {
  if (value === null || value === undefined || Number.isNaN(value)) {
    return EMPTY;
  }
  const text = value.toFixed(digits);
  // A reading of -0.01 V rounds to "-0.0", which reads as a fault rather than as zero.
  return /^-0(\.0*)?$/.test(text) ? text.slice(1) : text;
}

export function temp(value: number | null | undefined): string {
  return num(value, 1);
}

export function watts(value: number | null | undefined): string {
  return value === null || value === undefined ? EMPTY : Math.round(value).toString();
}

export function volts(value: number | null | undefined, digits = 1): string {
  return num(value, digits);
}

export function amps(value: number | null | undefined): string {
  return num(value, 1);
}

/** Current with its sign, so charging and discharging read differently at a glance. */
export function signedAmps(value: number | null | undefined): string {
  if (value === null || value === undefined) {
    return EMPTY;
  }
  return (value >= 0 ? '+' : '') + value.toFixed(1);
}

export function percent(value: number | null | undefined, digits = 1): string {
  return num(value, digits);
}

export function gallons(value: number | null | undefined): string {
  return num(value, 2);
}

/** Seconds as "1 h 12 m", the design's run-time format. */
export function hm(seconds: number | null | undefined): string {
  if (seconds === null || seconds === undefined) {
    return EMPTY;
  }
  if (seconds <= 0) {
    return '0 m';
  }
  const hours = Math.floor(seconds / 3600);
  const minutes = Math.floor((seconds % 3600) / 60);
  return hours ? `${hours} h ${minutes} m` : `${minutes} m`;
}

/** Seconds as "2:30", for countdowns. */
export function ms(seconds: number | null | undefined): string {
  const total = Math.max(0, Math.floor(seconds ?? 0));
  const minutes = Math.floor(total / 60);
  return `${minutes}:${String(total % 60).padStart(2, '0')}`;
}

/** Mountain time of day, e.g. "5:10 AM" — used for the morning's plan. */
export function atTime(iso: string | null | undefined): string {
  const date = toDate(iso);
  return date ? timeFormat.format(date) : EMPTY;
}

/** Mountain date and time, e.g. "Sep 12, 1:11 AM". */
export function atDateTime(iso: string | null | undefined): string {
  const date = toDate(iso);
  return date ? dayTimeFormat.format(date) : EMPTY;
}

/**
 * Relative wording for anything recent or imminent: "just now", "4 min ago", "in 38 min", "2 h 10 m ago", "3 d 4 h ago".
 * Takes the current time so a 1 Hz signal can drive it.
 */
export function relative(iso: string | null | undefined, now: number): string {
  const date = toDate(iso);
  if (!date) {
    return EMPTY;
  }

  const deltaSecs = Math.round((now - date.getTime()) / 1000);
  const past = deltaSecs >= 0;
  const secs = Math.abs(deltaSecs);

  if (secs < 10) {
    return past ? 'just now' : 'in a moment';
  }
  if (secs < 60) {
    return past ? `${secs} s ago` : `in ${secs} s`;
  }
  const mins = Math.floor(secs / 60);
  if (mins < 60) {
    return past ? `${mins} min ago` : `in ${mins} min`;
  }
  const hours = Math.floor(mins / 60);
  let text: string;
  if (hours < 24) {
    const rest = mins % 60;
    text = rest ? `${hours} h ${rest} m` : `${hours} h`;
  } else {
    const days = Math.floor(hours / 24);
    const rest = hours % 24;
    text = rest ? `${days} d ${rest} h` : `${days} d`;
  }
  return past ? `${text} ago` : `in ${text}`;
}

/** Seconds elapsed since a timestamp, for countdown maths. */
export function secondsSince(iso: string | null | undefined, now: number): number | null {
  const date = toDate(iso);
  return date ? Math.max(0, Math.round((now - date.getTime()) / 1000)) : null;
}

/** Seconds remaining until a timestamp. */
export function secondsUntil(iso: string | null | undefined, now: number): number | null {
  const date = toDate(iso);
  return date ? Math.max(0, Math.round((date.getTime() - now) / 1000)) : null;
}

export function toDate(iso: string | null | undefined): Date | null {
  if (!iso) {
    return null;
  }
  const date = new Date(iso);
  return Number.isNaN(date.getTime()) ? null : date;
}

/** Percentage clamped for a bar width, keeping a sliver visible at zero. */
export function barWidth(value: number | null | undefined): string {
  if (value === null || value === undefined) {
    return '0%';
  }
  return `${Math.max(2, Math.min(100, value))}%`;
}
