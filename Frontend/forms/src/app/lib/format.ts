// Browser locale on purpose: owners read dates in their own format.
export function localDate(iso: string): string {
  return new Date(iso).toLocaleDateString()
}

export function localDateTime(iso: string): string {
  return new Date(iso).toLocaleString()
}

const UNITS: [Intl.RelativeTimeFormatUnit, number][] = [
  ['day', 86_400_000],
  ['hour', 3_600_000],
  ['minute', 60_000],
]

/** "5 minutes ago" for recent times; under a minute is "just now". */
export function relativeTime(iso: string, now = Date.now()): string {
  const ms = new Date(iso).getTime() - now
  for (const [unit, size] of UNITS) {
    if (Math.abs(ms) >= size) {
      return new Intl.RelativeTimeFormat(undefined, { numeric: 'auto' }).format(
        Math.round(ms / size),
        unit,
      )
    }
  }
  return 'just now'
}

/** A compact gap for timelines: 45s, 12m, 3h, 2d. */
export function shortDuration(ms: number): string {
  const s = Math.max(0, Math.round(ms / 1000))
  if (s < 60) return `${s}s`
  if (s < 3600) return `${Math.round(s / 60)}m`
  if (s < 86_400) return `${Math.round(s / 3600)}h`
  return `${Math.round(s / 86_400)}d`
}

/** Bytes as people read them: 512 B, 114 MB, 37.2 GB (1 KB is 1024 B). */
export function formatBytes(bytes: number): string {
  const units = ['B', 'KB', 'MB', 'GB', 'TB']
  let value = bytes
  let unit = 0
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024
    unit++
  }
  return `${value.toFixed(unit > 0 && value < 100 ? 1 : 0)} ${units[unit]}`
}
