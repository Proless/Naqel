// Components draw only with tokens (ADR-0026): a colour, a length or a duration written in one is an error. The
// values live in src/styles/tokens.css, shared by every design, and in each design's folder, which this doesn't check.
/** @type {import('stylelint').Config} */
export default {
  ignoreFiles: ['src/styles/tokens.css', 'src/designs/**'],
  overrides: [{ files: ['**/*.vue'], customSyntax: 'postcss-html' }],
  rules: {
    'color-no-hex': true,
    'color-named': ['never', { ignoreProperties: ['/^(-webkit-)?mask/'] }],
    'function-disallowed-list': ['rgb', 'rgba', 'hsl', 'hsla', 'hwb', 'lab', 'lch', 'oklab', 'oklch', 'color'],
    // Any number with a unit of length or time, negative too, but 0; percentages, fr, vh and vw are layout, not values to keep
    'declaration-property-value-disallowed-list': [
      { '/.*/': ['/(?<![\\w.-])-?(?!0(\\.0+)?(px|r?em|ch|ms|s)\\b)\\d*\\.?\\d+(px|r?em|ch|pt|ms|s)\\b/'] },
      { message: (property, value) => `${property}: ${value} writes a value a token should give (src/styles/tokens.css)` },
    ],
  },
}
