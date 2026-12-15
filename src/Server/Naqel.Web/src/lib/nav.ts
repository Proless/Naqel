/** A section in a side bar's menu: where it goes, and how many of what it holds are under way. */
export interface NavItem {
  label: string
  icon: string
  to: string
  /** A count beside it, in one column with the others */
  count?: number
  /** Something under way that's moving right now, such as bytes */
  busy?: boolean
}

/** Sections under a label, or with none, such as those at the side bar's foot. */
export interface NavGroup {
  label?: string
  items: NavItem[]
}
