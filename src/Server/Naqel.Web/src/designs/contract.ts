/**
 * The design contract: the tokens every design gives values to, in its tokens.css. Components use these
 * and the shared tokens in styles/tokens.css only, so any design can draw them. contract.test.ts checks every design
 * against it.
 */

/** Tokens with a value for light, under :root[data-design='<id>'], and one for dark, under its .dark. */
export const schemeTokens = [
  // Surfaces: the page, what's raised on it (sheets, dialogs), and what's muted (hover, a progress track)
  '--color-surface-page',
  '--color-surface-raised',
  '--color-surface-muted',
  '--color-border',
  '--color-border-strong',
  '--color-text',
  '--color-text-muted',
  '--color-text-subtle',

  // The one accent: as a fill, on hover, as text, soft behind selected things, and text on it
  '--color-accent',
  '--color-accent-hover',
  '--color-accent-strong',
  '--color-accent-soft',
  '--color-on-accent',

  // A list's lines and its gutter's rule
  '--color-list-rule',
  '--color-list-gutter',

  // The side bar
  '--color-nav',
  '--color-nav-raised',
  '--color-nav-border',
  '--color-nav-text',
  '--color-nav-muted',
  '--color-nav-accent',

  // Ornaments' colours, in the side bar and on the page; transparent for none
  '--color-nav-ornament',
  '--color-page-ornament',

  // Status, only for status
  '--color-success',
  '--color-success-soft',
  '--color-warning',
  '--color-warning-icon',
  '--color-warning-soft',
  '--color-warning-border',
  '--color-danger',
  '--color-danger-soft',
  '--color-info',
  '--color-info-soft',

  '--color-tooltip-bg',
  '--color-tooltip-text',
  '--color-overlay',

  '--shadow-sm',
  '--shadow-md',
  '--shadow-lg',
] as const

/** Tokens with one value for both schemes, under :root[data-design='<id>']. */
export const designTokens = [
  // Fonts by use: titles, a page's sections' titles, text, and numbers and links
  '--font-heading',
  '--font-heading-word-spacing',
  '--font-section',
  '--font-section-word-spacing',
  '--font-body',
  '--font-numeric',
  '--font-numeric-stretch',
  '--font-numeric-size', // relative to the text around it
  // Letter spacing: small capitals, titles, numbers, the side bar's sections, a status's word and the wordmark
  '--tracking-caps',
  '--tracking-heading',
  '--tracking-numeric',
  '--tracking-nav',
  '--tracking-label',
  '--tracking-wordmark',
  '--tracking-wordmark-compact',

  '--radius-sm',
  '--radius-md',
  '--radius-lg',
  '--radius-full',

  // Ornaments: a pattern tile for masks, its size, and the shape of markers (a clip-path). A design without a pattern
  // still gives a tile, and makes the ornaments' colours transparent; one without a shape gives a circle
  '--ornament-pattern',
  '--ornament-size',
  '--marker-shape',

  // Motion
  '--ease-out',
  '--ease-reveal',
  '--duration-fast',
  '--duration-base',
  '--duration-slow',
  '--duration-reveal',
  '--duration-turn',
  '--duration-glow',
  '--stagger',
  '--reveal-offset', // how far, and how blurred, a page's parts settle in from
  '--reveal-blur',
] as const
