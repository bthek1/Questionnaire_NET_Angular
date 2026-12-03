// Browser locale on purpose: owners read dates in their own format.
export function localDate(iso: string): string {
  return new Date(iso).toLocaleDateString()
}

export function localDateTime(iso: string): string {
  return new Date(iso).toLocaleString()
}
