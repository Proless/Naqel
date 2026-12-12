import { computed, shallowRef, type Component } from 'vue'
import { kufic } from './kufic'
import { plain } from './plain'

/**
 * The parts a design may draw itself, where its stylesheet can't (ADR-0026); every part has a default, which a design
 * without its own uses. Each takes the props of its default.
 */
export interface DesignParts {
  /** Naqel's name and mark, in the side bar, on the sign-in page, and compact in the header on a phone */
  wordmark: Component
}

/** A design the web UI can be drawn in (ADR-0026), in light and dark. */
export interface Design {
  /** Its folder's name, and data-design on <html> while it's shown */
  id: string
  name: string
  /** What it looks like, in a few words, beside its name where it's chosen */
  description: string
  /** Its page, side bar and accent in light, as swatches where it's chosen: colours, as the tokens.css has them */
  swatches: readonly [page: string, nav: string, accent: string]
  parts?: Partial<DesignParts>
}

/** Every design, the first the one Naqel starts in. */
export const designs: readonly Design[] = [kufic, plain]

// The design shown: the one <html> names, as index.html set it
const shown = shallowRef(designs.find((design) => design.id === document.documentElement.dataset.design) ?? designs[0]!)

/** Shows a design: <html> names it, which its tokens and stylesheet follow, and its parts are drawn. */
export function showDesign(design: Design): void {
  document.documentElement.dataset.design = design.id
  shown.value = design
}

/** The design shown. */
export function useDesign() {
  return computed(() => shown.value)
}

/** A part as the design shown draws it, or its default. */
export function useDesignPart<K extends keyof DesignParts>(name: K, fallback: DesignParts[K]) {
  return computed(() => shown.value.parts?.[name] ?? fallback)
}
