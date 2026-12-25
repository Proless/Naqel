import { describe, expect, it } from 'vitest'
import { nextTick, ref } from 'vue'
import { useSelection } from './useSelection'

describe('what is selected in a list', () => {
  const list = () => ref(['a', 'b', 'c', 'd', 'e'])

  it('is what was toggled, and all from the last one to this as a range, whichever way', () => {
    const ids = list()
    const { selected, toggle } = useSelection(() => ids.value)

    toggle('d')
    toggle('b', true)
    expect([...selected.value].sort()).toEqual(['b', 'c', 'd'])
    // From b, as the last one, and off again as d was on
    toggle('c', true)
    expect([...selected.value]).toEqual(['d'])
  })

  it('has no range without one toggled before', () => {
    const ids = list()
    const { selected, toggle } = useSelection(() => ids.value)

    toggle('c', true)
    expect([...selected.value]).toEqual(['c'])
  })

  it('is all, some or none of the list', () => {
    const ids = list()
    const { selected, all, toggle, selectAll, clear } = useSelection(() => ids.value)

    expect(all.value).toBe(false)
    toggle('a')
    expect(all.value).toBe('indeterminate')
    selectAll()
    expect(all.value).toBe(true)
    expect(selected.value.size).toBe(5)
    clear()
    expect(all.value).toBe(false)
  })

  it('loses what leaves the list, for good', async () => {
    const ids = list()
    const { selected, selectAll } = useSelection(() => ids.value)

    selectAll()
    ids.value = ['b', 'd']
    await nextTick()
    expect([...selected.value]).toEqual(['b', 'd'])
    ids.value = ['a', 'b', 'd']
    await nextTick()
    expect([...selected.value]).toEqual(['b', 'd'])
  })
})
