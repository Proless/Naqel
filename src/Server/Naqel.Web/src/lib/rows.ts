/** Which rows of a long table are drawn, and how much room those before and after them take. */
export interface RowsInView {
  /** The first row drawn, and the one after the last. */
  start: number
  end: number
  /** The height of the rows before and after them, in pixels. */
  before: number
  after: number
}

/**
 * The rows of a long table to draw: those in view and a few before and after them, so scrolling a little shows no gap.
 * Every row is as high as the others.
 * @param count How many rows there are
 * @param height A row's height, in pixels
 * @param above How far the first row is above the top of the window, in pixels; negative below it
 * @param room The window's height, in pixels
 * @param spare How many to draw before and after those in view
 */
export function rowsInView(count: number, height: number, above: number, room: number, spare = 12): RowsInView {
  const within = (row: number) => Math.min(count, Math.max(0, row))
  const start = within(Math.floor(above / height) - spare)
  const end = within(Math.ceil((above + room) / height) + spare)
  return { start, end, before: start * height, after: (count - end) * height }
}
