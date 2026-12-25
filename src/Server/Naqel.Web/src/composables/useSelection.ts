import { computed, shallowRef, watch } from 'vue'

/**
 * Which of a list are selected, by their ids: one at a time, or, as a range, all from the last one selected to this. What's
 * no longer in the list, such as after filtering it, isn't selected anymore, so nothing is done with what isn't seen.
 */
export function useSelection(ids: () => string[]) {
  const listed = computed(ids)
  const selected = shallowRef<ReadonlySet<string>>(new Set())
  let last: string | null = null

  watch(listed, (now) => {
    if (selected.value.size === 0) return
    const there = new Set(now)
    const left = [...selected.value].filter((id) => there.has(id))
    if (left.length < selected.value.size) selected.value = new Set(left)
  })

  function toggle(id: string, range = false): void {
    const next = new Set(selected.value)
    const select = !next.has(id)
    const from = range && last !== null ? listed.value.indexOf(last) : -1
    const to = listed.value.indexOf(id)
    const some = from >= 0 && to >= 0 ? listed.value.slice(Math.min(from, to), Math.max(from, to) + 1) : [id]
    for (const each of some) {
      if (select) next.add(each)
      else next.delete(each)
    }
    selected.value = next
    last = id
  }

  return {
    selected,
    /** Whether all are: 'indeterminate' when only some are. */
    all: computed(() => (selected.value.size === 0 ? false : selected.value.size === listed.value.length ? true : ('indeterminate' as const))),
    toggle,
    selectAll: (): void => void (selected.value = new Set(listed.value)),
    clear(): void {
      selected.value = new Set()
      last = null
    },
  }
}
