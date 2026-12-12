/** Whether the UI is light, dark, or as the system is, as Naqel's settings keep it. */
export type Scheme = 'System' | 'Light' | 'Dark'

/** The design and scheme the UI is drawn in (ADR-0026). */
export interface Appearance {
  design: string
  scheme: Scheme
}

/**
 * Where this browser remembers the appearance last shown, only to start in it before the settings arrive, or while
 * they can't, such as on the sign-in page; index.html reads it too.
 */
export const appearanceKey = 'naqel-appearance'

const schemes: readonly Scheme[] = ['System', 'Light', 'Dark']

/** The appearance remembered, or null when there's none or it's not one. */
export function remembered(text: string | null): Appearance | null {
  try {
    const value = JSON.parse(text ?? 'null') as Partial<Appearance> | null
    return value && typeof value.design === 'string' && schemes.includes(value.scheme as Scheme) ? { design: value.design, scheme: value.scheme! } : null
  } catch {
    return null
  }
}

/** Whether a scheme shows dark, on a system that prefers dark or not. */
export function showsDark(scheme: Scheme, systemDark: boolean): boolean {
  return scheme === 'Dark' || (scheme === 'System' && systemDark)
}

/** A design by its id, or the first when the UI doesn't know it, such as one a newer version chose. */
export function designById<T extends { id: string }>(id: string | undefined, designs: readonly T[]): T {
  return designs.find((design) => design.id === id) ?? designs[0]!
}
