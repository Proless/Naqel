// The Kufic ledger (ADR-0025): Reem Kufi for titles, Readex Pro for text and Martian Mono for numbers and links, all
// three with Arabic and bundled with the UI; its tokens, its stylesheet, and its wordmark
import '@fontsource-variable/reem-kufi'
import '@fontsource-variable/readex-pro'
import '@fontsource-variable/martian-mono/standard.css'
import './tokens.css'
import './design.css'
import type { Design } from '../index'
import Wordmark from './Wordmark.vue'

export const kufic: Design = {
  id: 'kufic',
  name: 'Kufic ledger',
  description: 'Parchment, lapis and copper, with Kufi titles and a girih pattern.',
  swatches: ['#f1eadb', '#17204a', '#a64b22'],
  parts: { wordmark: Wordmark },
}
