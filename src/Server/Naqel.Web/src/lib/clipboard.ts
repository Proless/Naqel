/** Copies text, also where the clipboard API isn't offered, as on a server reached over plain HTTP. */
export async function copyText(text: string): Promise<void> {
  if (navigator.clipboard && window.isSecureContext) {
    await navigator.clipboard.writeText(text)
    return
  }
  // Beside what has the focus: an open menu or dialog takes it back from anything outside it, and nothing would be copied
  const focused = document.activeElement instanceof HTMLElement && document.activeElement !== document.body ? document.activeElement : null
  const area = document.createElement('textarea')
  area.value = text
  area.setAttribute('readonly', '')
  area.style.position = 'fixed'
  area.style.opacity = '0'
  const beside = focused?.parentElement ?? document.body
  beside.appendChild(area)
  area.focus({ preventScroll: true })
  area.select()
  const copied = document.activeElement === area && document.execCommand('copy')
  area.remove()
  focused?.focus({ preventScroll: true })
  if (!copied) {
    throw new Error("The browser didn't let the page copy")
  }
}
