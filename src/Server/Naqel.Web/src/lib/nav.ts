/** A section in a side bar's menu: where it goes, and how many of what it holds are under way. */
export interface NavItem {
  label: string
  icon: string
  to: string
  /** Shown as the section only on its own address, not on those below it */
  exact?: boolean
  /** A count beside it, in one column with the others */
  count?: number
  /** Something under way that's moving right now, such as bytes */
  busy?: boolean
  /** Sections that hang from it, such as an engine's page from the transfers */
  children?: NavItem[]
}

/** Sections under a label, or with none, such as those at the side bar's foot. */
export interface NavGroup {
  label?: string
  items: NavItem[]
}

/** Every section in a group, those that hang from another after it, each with its depth: 0, or 1 below another. */
export function flatten(group: NavGroup): { item: NavItem; depth: 0 | 1; parent: boolean }[] {
  return group.items.flatMap((item) => [
    { item, depth: 0 as const, parent: (item.children?.length ?? 0) > 0 },
    ...(item.children ?? []).map((child) => ({ item: child, depth: 1 as const, parent: false })),
  ])
}
