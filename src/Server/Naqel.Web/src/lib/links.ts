import type { components } from '../api/schema'
import { isMagnet } from './format'

export type TransferFileLinks = components['schemas']['TransferFileLinks']

/** A link of a transfer: the one it was added with, the content's own, or one that leads there, such as a torrent's magnet link. */
export interface TransferLink {
  link: string
  kind: 'original' | 'direct' | 'magnet' | 'via'
}

/** The links of a file of a transfer, or of all of it, without a name. */
export interface LinkGroup {
  name: string
  links: TransferLink[]
}

/**
 * The links of a transfer to copy, each once: the one it was added with, with those that lead to all of it, and then each file's,
 * or all together where it's one file. A torrent added by its magnet link isn't given another, whatever that one's trackers are.
 */
export function linksOf(reference: string, files: readonly TransferFileLinks[]): LinkGroup[] {
  const seen = new Set([reference])
  const whole: LinkGroup = { name: '', links: [{ link: reference, kind: 'original' }] }
  const groups = [whole]
  for (const file of files) {
    const links: TransferLink[] = []
    for (const { link, isDirect } of file.links) {
      const magnet = isMagnet(link)
      if (seen.has(link) || (magnet && isMagnet(reference))) continue
      seen.add(link)
      // The torrent's own, which each of its files says
      if (magnet) whole.links.push({ link, kind: 'magnet' })
      else links.push({ link, kind: isDirect ? 'direct' : 'via' })
    }
    if (links.length > 0) groups.push({ name: file.name, links })
  }
  return groups.length === 2 ? [{ name: '', links: groups.flatMap((group) => group.links) }] : groups
}
