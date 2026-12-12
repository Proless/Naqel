// Components draw only with tokens (ADR-0026): a colour, a length or a duration written in one is an error. The values
// live in src/styles/tokens.css, shared by every design, and in each design's folder, which this doesn't check. And
// they draw with the sides of a line, its start and its end, which turn with its direction, not left and right
// (ADR-0027).
/** @type {import('stylelint').Config} */
export default {
  ignoreFiles: ['src/styles/tokens.css', 'src/designs/**'],
  overrides: [{ files: ['**/*.vue'], customSyntax: 'postcss-html' }],
  rules: {
    // Right to left as well as left to right (ADR-0027): sides are the start and the end of a line, never left or right
    'property-disallowed-list': ['/^(margin|padding|border)-(left|right)/', 'left', 'right', '/^border-(top|bottom)-(left|right)-radius$/'],
    // Vue's :global() makes the whole selector global and drops what follows it: `:global(.a) .b` is `.a`. A scoped
    // style needs no :global() for an ancestor, as `.a .b` puts the scope on .b only
    'selector-pseudo-class-disallowed-list': [['global'], { message: () => ':global() drops the rest of its selector in Vue: write `.a .b`, scoped on .b only' }],
    'color-no-hex': true,
    'color-named': ['never', { ignoreProperties: ['/^(-webkit-)?mask/'] }],
    'function-disallowed-list': ['rgb', 'rgba', 'hsl', 'hsla', 'hwb', 'lab', 'lch', 'oklab', 'oklch', 'color'],
    // Any number with a unit of length or time, negative too, but 0; percentages, fr, vh and vw are layout, not values to keep
    'declaration-property-value-disallowed-list': [
      { '/.*/': ['/(?<![\\w.-])-?(?!0(\\.0+)?(px|r?em|ch|ms|s)\\b)\\d*\\.?\\d+(px|r?em|ch|pt|ms|s)\\b/'], 'text-align': ['left', 'right'], float: ['left', 'right'] },
      {
        message: (property, value) =>
          /^(text-align|float)$/.test(property)
            ? `${property}: ${value} is a side, which turns in right to left: use start or end`
            : `${property}: ${value} writes a value a token should give (src/styles/tokens.css)`,
      },
    ],
  },
}
