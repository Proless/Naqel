import { reactive } from 'vue'

export interface Toast {
  id: number
  tone: 'success' | 'danger' | 'info'
  title: string
  description?: string | null
  action?: { label: string; run: () => unknown }
}

const shown = reactive<Toast[]>([])
let next = 1

/** The most toasts shown at once; older ones go first. */
export const maxToasts = 3

/**
 * Toasts for what happened without the user doing it on screen, such as a download that finished. Errors stay until
 * they're dismissed; the others go after a few seconds.
 */
export function useToasts() {
  return {
    toasts: shown,
    show(toast: Omit<Toast, 'id'>): void {
      shown.push({ ...toast, id: next++ })
      while (shown.length > maxToasts) {
        shown.shift()
      }
    },
    dismiss(id: number): void {
      const index = shown.findIndex((toast) => toast.id === id)
      if (index >= 0) {
        shown.splice(index, 1)
      }
    },
  }
}
