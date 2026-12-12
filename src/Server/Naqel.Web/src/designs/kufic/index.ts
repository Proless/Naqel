// The Kufic ledger (ADR-0025): Reem Kufi for titles, Readex Pro for text and Martian Mono for numbers and links, all
// three with Arabic and bundled with the UI, and its tokens
import '@fontsource-variable/reem-kufi'
import '@fontsource-variable/readex-pro'
import '@fontsource-variable/martian-mono/standard.css'
import './tokens.css'
import type { Design } from '../index'

export const kufic: Design = { id: 'kufic', name: 'Kufic ledger' }
