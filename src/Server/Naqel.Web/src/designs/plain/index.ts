// Plain (ADR-0026): the system's own fonts, so nothing to bundle; its tokens, and no stylesheet or parts of its own,
// so every part is drawn as it is by default
import './tokens.css'
import type { Design } from '../index'

export const plain: Design = {
  id: 'plain',
  name: 'Plain',
  description: "Neutral greys and one blue, in your system's own fonts, without ornaments.",
  swatches: ['#f5f6f8', '#ffffff', '#3451c6'],
}
