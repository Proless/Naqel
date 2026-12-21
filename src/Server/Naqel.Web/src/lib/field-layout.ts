import { inject, provide, type InjectionKey } from 'vue'
import type { SettingDefinition } from './settings'

/**
 * How the fields of a form are laid out: `rows`, each with its label beside it, for a page's settings; `grid`, two
 * beside each other, for a dialog; `chips`, small and in a line with their names in them, for the options of an item in a
 * list; or `stack`, one below another, for one field alone. All are one column where there's no room.
 */
export type FieldLayout = 'rows' | 'grid' | 'chips' | 'stack'

const key: InjectionKey<FieldLayout> = Symbol('field layout')
export const provideFieldLayout = (layout: FieldLayout): void => provide(key, layout)
export const useFieldLayout = (): FieldLayout => inject(key, 'stack')

type Field = Pick<SettingDefinition, 'kind'> & Partial<Pick<SettingDefinition, 'multiline'>>

/**
 * Which fields of a grid take its whole width, in their order: those of several lines, and one of an odd run, so no
 * place stays empty; the one that leaves a number or a secret beside what it belongs to, a port beside its server and a
 * password beside its user name. On-off switches pair only with each other, as they have no label above them.
 */
export function wideFields(fields: readonly Field[]): boolean[] {
  const wide = fields.map(() => false)
  let start = 0
  while (start < fields.length) {
    if (fields[start]!.multiline) {
      wide[start++] = true
      continue
    }
    let end = start + 1
    while (end < fields.length && !fields[end]!.multiline && (fields[end]!.kind === 'Boolean') === (fields[start]!.kind === 'Boolean')) end++
    if ((end - start) % 2 === 1) wide[aloneIn(fields, start, end)] = true
    start = end
  }
  return wide
}

// The one of an odd run to stand alone: every other keeps its order in pairs, so it's at an even place
function aloneIn(fields: readonly Field[], start: number, end: number): number {
  let best = start
  let most = -1
  for (let alone = start; alone < end; alone += 2) {
    let belonging = 0
    for (let first = start; first < end; first += first === alone ? 1 : 2) {
      if (first !== alone && ['Number', 'Secret'].includes(fields[first + 1]!.kind) && fields[first]!.kind === 'Text') belonging++
    }
    if (belonging > most) [best, most] = [alone, belonging]
  }
  return best
}
