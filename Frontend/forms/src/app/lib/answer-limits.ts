/** The largest file a question takes. SurveyJS shows its own error under the question above it. */
export const MAX_FILE_BYTES = 5 * 1024 * 1024

/**
 * One answer as JSON. The server refuses a command over 7 MB (RespondentLimits.PayloadBytes):
 * a file grows by a third as base64 text, and the name and title of the question come on top.
 */
export const MAX_ANSWER_BYTES = 7 * 1024 * 1024 - 16 * 1024

export const ANSWER_TOO_LARGE =
  'This answer is too large to save, so it was not changed. Its files may be at most 5 MB together.'

export function isTooLarge(value: unknown): boolean {
  const json = JSON.stringify(value) ?? ''
  // A character takes 3 bytes at most, so a short text needs no count.
  return json.length * 3 > MAX_ANSWER_BYTES && new Blob([json]).size > MAX_ANSWER_BYTES
}
