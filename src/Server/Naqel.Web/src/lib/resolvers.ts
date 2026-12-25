import type { LinkResolvers, ResolverInfo } from '../stores/resolvers'

/** The order in Settings after moving a resolver up or down among those shown; names nothing has now stay where they are. */
export function movedOrder(order: readonly string[], shown: readonly string[], name: string, by: -1 | 1): string[] {
  const next = [...shown]
  const at = next.indexOf(name)
  if (at < 0 || at + by < 0 || at + by >= next.length) return [...order]
  next.splice(at, 1)
  next.splice(at + by, 0, name)
  // One whose plugin is away keeps its place after the same one as before
  for (const [i, gone] of order.entries()) {
    if (next.includes(gone)) continue
    const before = order[i - 1]
    next.splice(before === undefined ? 0 : next.indexOf(before) + 1, 0, gone)
  }
  return next
}

const isWeb = (link: string) => /^https?:/i.test(link)

/** The resolvers to choose from for a link: those that take it, and for a web address those that can be tried on any. */
export function choicesFor(link: string, found: LinkResolvers | undefined, all: readonly ResolverInfo[]): string[] {
  return all.filter((each) => found?.names.includes(each.name) || (each.acceptsAnyLink && isWeb(link))).map((each) => each.name)
}
