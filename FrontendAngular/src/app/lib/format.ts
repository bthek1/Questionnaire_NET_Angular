// Matches the React pages, which used the browser's locale via toLocaleDateString().
export function localDate(iso: string): string {
  return new Date(iso).toLocaleDateString()
}

export function localDateTime(iso: string): string {
  return new Date(iso).toLocaleString()
}
