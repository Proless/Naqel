/** What went wrong, for the user: an error's message, such as the server's in the UI's language, or whatever else was thrown, as text. */
export function messageOf(failure: unknown): string {
  return failure instanceof Error ? failure.message : String(failure)
}
