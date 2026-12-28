/**
 * How Nuxt UI's components are drawn beyond their colours, which are tokens (tokens.css): controls are 36px high, a
 * button's words are semibold, a field's edge stands out from a button's, a tooltip is inverted, and what's above the
 * page casts one shadow. vite.config.ts gives it to Nuxt UI, which builds it in.
 */
const size = { defaultVariants: { size: 'lg' } } as const
const field = { ...size, variants: { variant: { outline: 'ring-(color:--color-border-field)' } } } as const
const above = 'shadow-(--shadow-lg)'
const overlay = 'bg-(--color-overlay)'

export const theme = {
  colors: { primary: 'green', neutral: 'slate' },
  button: {
    ...size,
    slots: { base: 'font-semibold' },
    compoundVariants: [{ color: 'primary', variant: 'solid', class: 'hover:bg-(--color-accent-hover) active:bg-(--color-accent-hover)' }],
  },
  fieldGroup: size,
  input: field,
  // Its buttons leave its words all the room there is, as in the two beside each other on a phone
  inputNumber: {
    ...field,
    compoundVariants: [
      { decrement: true, size: 'lg', class: 'ps-9' },
      { increment: true, size: 'lg', class: 'pe-9' },
    ],
  },
  inputTags: field,
  select: field,
  selectMenu: field,
  textarea: field,
  // The one chosen lies raised on its track, as the current page's name does in the side bar
  tabs: {
    compoundVariants: [
      { color: 'neutral', variant: 'pill', class: { list: 'bg-(--color-surface-page)', indicator: 'bg-default ring ring-default shadow-(--shadow-sm)', trigger: 'data-[state=active]:text-highlighted' } },
    ],
  },
  // What's turned on, checked or chosen is told from its surface when it isn't, as a field is
  switch: { slots: { base: 'data-[state=unchecked]:bg-(--color-border-field)' } },
  checkbox: { slots: { base: 'ring-(color:--color-border-field)' } },
  radioGroup: { slots: { base: 'ring-(color:--color-border-field)' } },
  tooltip: { slots: { content: 'bg-inverted text-inverted ring-0' } },
  // Its title is often a file's name, long and without a space, and keeps clear of the button that closes it
  modal: { slots: { wrapper: 'min-w-0 pe-10 wrap-anywhere' }, variants: { fullscreen: { false: { content: above } }, overlay: { true: { overlay } } } },
  slideover: { slots: { overlay, content: `sm:${above}` } },
  dropdownMenu: { slots: { content: above } },
  // What went wrong often names a file, long and without a space
  alert: { slots: { title: 'wrap-anywhere', description: 'wrap-anywhere' } },
  toast: { slots: { root: above, title: 'wrap-anywhere', description: 'wrap-anywhere' } },
} as const
