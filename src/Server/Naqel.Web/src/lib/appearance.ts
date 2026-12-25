/** Whether the UI is light, dark, or as the system is, as Naqel's settings keep it. */
export type Scheme = 'System' | 'Light' | 'Dark'

/**
 * Where this browser remembers the scheme last shown, only to start in it before the settings arrive, or while they
 * can't, such as on the sign-in page; index.html reads it too.
 */
export const schemeKey = 'naqel-scheme'

const schemes: readonly string[] = ['System', 'Light', 'Dark'] satisfies Scheme[]

/** The scheme remembered, or null when there's none or it's not one. */
export function remembered(text: string | null): Scheme | null {
  return text !== null && schemes.includes(text) ? (text as Scheme) : null
}

/** Whether a scheme shows dark, on a system that prefers dark or not. */
export function showsDark(scheme: Scheme, systemDark: boolean): boolean {
  return scheme === 'Dark' || (scheme === 'System' && systemDark)
}
