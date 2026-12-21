// An SVG imported `with { loader: 'file' }` is built as an asset; the import is its URL.
declare module '*.svg' {
  const url: string
  export default url
}
