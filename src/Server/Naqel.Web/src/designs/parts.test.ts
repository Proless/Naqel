import { afterEach, describe, expect, it } from 'vitest'
import { defineComponent } from 'vue'
import { designs, showDesign, useDesign, useDesignPart } from './index'
import Wordmark from './kufic/Wordmark.vue'

const fallback = defineComponent({ name: 'Fallback', render: () => null })
const plain = { id: 'plain-test', name: 'Plain', description: '', swatches: ['', '', ''] } as const

afterEach(() => showDesign(designs[0]!))

describe("a design's parts", () => {
  it("are the design's own where it draws them", () => {
    showDesign(designs.find((design) => design.id === 'kufic')!)
    expect(useDesignPart('wordmark', fallback).value).toBe(Wordmark)
  })

  it("are the defaults where it doesn't, and follow the design shown", () => {
    const wordmark = useDesignPart('wordmark', fallback)
    showDesign(plain)
    expect(wordmark.value).toBe(fallback)
    expect(useDesign().value.id).toBe('plain-test')
    expect(document.documentElement.dataset.design).toBe('plain-test')
  })
})
