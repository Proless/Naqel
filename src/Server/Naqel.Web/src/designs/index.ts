import { kufic } from './kufic'

/** A design the web UI can be drawn in (ADR-0026), in light and dark: its folder's name and what it's called. */
export interface Design {
  id: string
  name: string
}

/** Every design, the first the one Naqel starts in. */
export const designs: readonly Design[] = [kufic]
