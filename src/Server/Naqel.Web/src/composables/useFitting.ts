import { useEventListener, useResizeObserver } from '@vueuse/core'
import { computed, onMounted, ref, type MaybeRefOrGetter, toValue } from 'vue'

/**
 * The first of the texts that fits in an input as its placeholder, whatever the language, or the last, the shortest: a
 * placeholder that doesn't fit is cut off, as an input has one line.
 */
export function useFitting(input: () => HTMLInputElement | null | undefined, texts: MaybeRefOrGetter<string[]>) {
  const width = ref(Infinity)
  const font = ref('')
  let context: CanvasRenderingContext2D | null = null

  function measure(): void {
    const element = input()
    if (!element) return
    const style = getComputedStyle(element)
    context ??= document.createElement('canvas').getContext('2d')
    font.value = `${style.fontWeight} ${style.fontSize} ${style.fontFamily}`
    width.value = element.getBoundingClientRect().width - parseFloat(style.paddingInlineStart) - parseFloat(style.paddingInlineEnd)
  }
  onMounted(measure)
  useResizeObserver(input, measure)
  // The page's own font may come after it's first drawn
  const fonts = ref(0)
  useEventListener(() => document.fonts, 'loadingdone', () => fonts.value++)

  return computed(() => {
    void fonts.value
    const all = toValue(texts)
    if (!font.value || !context) return all[0]!
    context.font = font.value
    return all.find((text) => context!.measureText(text).width <= width.value) ?? all.at(-1)!
  })
}
