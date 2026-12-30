import { defineStore } from 'pinia'
import { computed, ref, watch } from 'vue'
import { useLinkInspections } from '../composables/useLinkInspections'
import { useLinkResolvers } from '../composables/useLinkResolvers'
import { t } from '../i18n'
import { translatePlugin } from '../i18n/plugins'
import { parseLinks } from '../lib/actions'
import { isOfDevice, placeholderOf, type DeviceEntry } from '../lib/device-files'
import { messageOf } from '../lib/errors'
import { folderOfLink, uploadLink, type PickedItem } from '../lib/files'
import { typeOf, type NewTransfer, type TransferType, type WriteMode } from '../lib/jobs'
import { nameOf, notAdded, totalSize, withItems, type NewItem } from '../lib/new-transfers'
import { placeOf } from '../lib/destinations'
import { choiceSize } from '../lib/inspections'
import { catalogQueryFor } from '../lib/plugins'
import { mostInWorkFolder } from '../lib/server-settings'
import { chosenSize, itemsBlocks } from '../lib/views'
import { useDesktop } from './desktop'
import { useDeviceFiles } from './device-files'
import { useLocations } from './locations'
import { useResolvers } from './resolvers'
import { useServer } from './server'
import { useSettings } from './settings'
import { useTransfers } from './transfers'

/** Where the rules say, as a choice of where transfers go. */
export const RULES = '__rules__'
/** A link to upload to, typed in a field of its own, as a choice of where transfers go. */
export const UPLOAD_LINK = '__link__'

// The biggest file the server keeps to open
const MOST_STORED = 20_000_000

/**
 * New: the links and files to transfer, where they go and how, from the first of them until they're added or it's closed. It's
 * the same on every page and stays while the user is on another; what couldn't be added stays in it too, saying why. What's
 * chosen starts from the settings, until it's chosen here, so nothing that loads later undoes a choice.
 */
export const useNewTransfer = defineStore('new-transfer', () => {
  const transfers = useTransfers()
  const settings = useSettings()
  const server = useServer()
  const locations = useLocations()
  const desktop = useDesktop()
  const resolvers = useResolvers()
  const deviceFiles = useDeviceFiles()

  const open = ref(false)
  /** Counts each start, also of links that join those there, so what shows New can bring it into view. */
  const started = ref(0)
  /** What's typed as a link and not entered yet. */
  const text = ref('')
  const items = ref<NewItem[]>([])
  const problem = ref<string | null>(null)
  const links = computed(() => items.value.filter((item) => !item.file).map((item) => item.reference))

  // Where they go: where the rules say, once there are some, or the default location, or the first there is
  const hasRules = computed(() => settings.current?.rules.some((rule) => rule.enabled) ?? false)
  const chosenTo = ref<string | undefined>()
  const to = computed({
    get: () => chosenTo.value ?? (hasRules.value ? RULES : (server.defaultDestination ?? locations.all.find((location) => location.available)?.uri)),
    set: (value: string | undefined) => (chosenTo.value = value),
  })
  const uploadTo = ref('')
  /** The folders of the computer picked so far, by the desktop app, which stay there to choose again. */
  const folders = ref<{ path: string; uri: string }[]>([])

  // What they do with a file that's there, and their labels
  const chosenMode = ref<WriteMode | undefined>()
  const writeMode = computed({
    get: () => chosenMode.value ?? settings.current?.writeMode ?? 'KeepBoth',
    set: (mode: WriteMode) => (chosenMode.value = mode),
  })
  const labels = ref<string[]>([])
  // Whether files of a location are moved to another instead of copied
  const wantsMove = ref(false)

  // Which resolver gets the links: for undefined, each the first that takes it, or one chosen for all; one that takes any link,
  // such as yt-dlp, takes pages of sites it doesn't list, and another refuses what it doesn't take, saying why
  const resolver = ref<string | undefined>()
  const { choices: resolverNames, known, takersOf, automaticOf } = useLinkResolvers(links)
  // One that takes none of the links any more isn't kept
  watch([resolverNames, known], () => {
    if (resolver.value && known.value && !resolverNames.value.includes(resolver.value)) resolver.value = undefined
  })
  // Each link's resolver looks at it, and asks for its transfer with a form of its own, such as a video's qualities
  const { stateOf, look, isPage, offerOf, ask, transfersOf, unchosen } = useLinkInspections(links, resolver, { takersOf, automaticOf }, (link) => items.value.find((item) => item.reference === link)?.resolver)

  // One chosen for all is for those handed over for another, too
  watch(resolver, () => (items.value = items.value.map((item) => ({ ...item, resolver: undefined }))), { flush: 'sync' })

  // What was wrong goes once something it was about changes, at once, so what's found wrong in the same step stays
  watch([text, items, to, uploadTo, resolver], () => (problem.value = null), { flush: 'sync' })

  /** Takes in links pasted, dropped or handed over, or for none what's typed; what isn't a link stays to be typed, saying so. */
  function take(some?: string, by?: string): boolean {
    const { links: found, invalid } = parseLinks(some ?? text.value)
    // One that's there already goes to the resolver it's handed over for now
    if (by) found.filter((link) => stateOf(link) && stateOf(link)!.asked !== by).forEach((link) => ask(link, by))
    items.value = withItems(items.value, found.map((reference) => ({ reference, resolver: by, file: (!by && folderOfLink(reference)) || undefined })))
    text.value = [some === undefined ? '' : text.value.trim(), ...invalid].filter(Boolean).join(' ')
    if (invalid.length > 0) problem.value = t('transfers.adding.notALink', { text: invalid[0]! })
    return invalid.length === 0
  }

  /** Opens New with what's typed, or has links join what's in it already, for a resolver where whoever hands them over says. */
  function start(some = '', by?: string): void {
    if (!open.value) {
      open.value = true
      void locations.load().catch(() => undefined)
      if (text.value.trim()) take()
    }
    if (some.trim()) take(some, by)
    started.value++
  }

  // Whether files are looked at, or kept with the server, before they're listed
  const storing = ref(false)

  /**
   * Takes files and folders of a location or of the computer: one that another resolver than Naqel's own opens, such as a torrent file, as a
   * link, whose row says so and lets it be transferred itself instead.
   */
  async function addFiles(files: readonly PickedItem[]): Promise<void> {
    if (files.length === 0) return
    start()
    storing.value = true
    try {
      const openers = await openersAt(files.map(({ uri, isFolder }) => (isFolder ? null : uri)))
      items.value = withItems(items.value, files.map((file, i) => ({ reference: file.uri, file: openers[i] ? undefined : file })))
    } catch (failure) {
      problem.value = messageOf(failure)
    } finally {
      storing.value = false
    }
  }
  // Which resolver opens each file by itself, for the links given: undefined for none but Naqel's own, which transfers it
  async function openersAt(links: readonly (string | null)[]): Promise<(string | undefined)[]> {
    const asked = links.filter((link) => link !== null)
    const found = asked.length > 0 ? await resolvers.find(asked) : []
    const openers = new Map(asked.map((link, i) => [link, found[i]!.automatic]))
    return links.map((link) => (link !== null && openers.get(link)) || undefined).map((name) => (name === 'naqel' ? undefined : name))
  }

  /**
   * Takes files and folders of this device, which a server can't read by itself: a small file a resolver opens, such as a torrent
   * file, is kept with the server and goes on as a link, and all else is sent once its transfer reads it.
   */
  async function addFromDevice(finding: Promise<DeviceEntry[]>): Promise<void> {
    start()
    storing.value = true
    try {
      const entries = await finding
      // As it would the same file in a location
      const openers = await openersAt(entries.map((entry) => (entry.isFolder || entry.size > MOST_STORED ? null : `location://from-your-device/${encodeURIComponent(entry.name)}`)))
      for (const [i, device] of entries.entries()) {
        const opener = openers[i]
        items.value = withItems(items.value, [opener ? await opened(device, opener) : itself(device)])
      }
    } catch (failure) {
      problem.value = messageOf(failure)
    } finally {
      storing.value = false
    }
  }
  const opened = async (device: DeviceEntry, opener: string): Promise<NewItem> => ({ reference: await transfers.storeFile(device.files[0]!.file), device, opener })
  const itself = (device: DeviceEntry, opener?: string): NewItem => {
    const reference = placeholderOf(device)
    return { reference, device, opener, file: { name: device.name, uri: reference, isFolder: device.isFolder, size: device.size } }
  }

  /** Has a file of this device that a resolver opens be transferred itself, or opened again. */
  async function switchOpening(item: NewItem): Promise<void> {
    const { device, opener } = item
    if (!device || !opener) return
    storing.value = true
    try {
      const other = item.file ? await opened(device, opener) : itself(device, opener)
      items.value = items.value.map((each) => (each.reference === item.reference ? other : each))
    } catch (failure) {
      problem.value = messageOf(failure)
    } finally {
      storing.value = false
    }
  }

  function remove(reference: string): void {
    items.value = items.value.filter((item) => item.reference !== reference)
  }

  // Not one another resolver opens, such as a torrent file, nor a whole location
  const isMovable = (item: NewItem): boolean => Boolean(placeOf(item.reference)?.folder) && resolverOf(item) === 'naqel'
  /** Whether there's a choice to move: files or folders of a location, going to a location. */
  const canMove = computed(() => placeOf(to.value) !== null && items.value.some(isMovable))
  const move = computed({ get: () => canMove.value && wantsMove.value, set: (on: boolean) => (wantsMove.value = on) })
  const isMoved = (item: NewItem): boolean => move.value && isMovable(item)

  // A link is one transfer, or one for each of what it holds; a folder goes into one of its name, as copying one does anywhere
  const planned = computed(() =>
    items.value.map((item) => {
      const transfers: NewTransfer[] = item.file
        ? [{ reference: item.reference, folder: item.file.isFolder ? item.file.name : undefined, resolver: 'naqel' }]
        : transfersOf(item.reference).map((transfer) => ({ ...transfer, resolver: transfer.resolver ?? resolver.value }))
      return { item, transfers: isMoved(item) ? transfers.map((transfer) => ({ ...transfer, resolver: 'naqel', move: true })) : transfers }
    }),
  )
  const count = computed(() => planned.value.reduce((sum, each) => sum + each.transfers.length, 0))

  /** Whether something is sent by this page, which has to stay open for it. */
  const fromDevice = computed(() => items.value.some((item) => item.device && isOfDevice(item.reference)))

  /** Whether an item is downloaded, uploaded, copied or moved, from where it's from and where they go. */
  function typeFor(item: NewItem): TransferType {
    const destination = to.value === UPLOAD_LINK ? uploadTo.value : to.value === RULES || !to.value ? 'location:' : to.value
    return typeOf({ reference: item.reference, destination, resolver: resolverOf(item), move: isMoved(item) })
  }
  const resolverOf = (item: NewItem): string => (item.file ? null : (stateOf(item.reference)?.asked ?? resolver.value ?? automaticOf(item.reference))) ?? 'naqel'

  // What would take what comes in any order, such as a torrent, where they go in order
  const goingInOrder = computed(() => {
    const place = placeOf(to.value)
    const goesInOrder = to.value === UPLOAD_LINK || locations.all.some((location) => location.name === place?.name && location.available && !location.abilities.randomAccess)
    return goesInOrder ? items.value.filter((item) => resolvers.needsRandomAccess(resolverOf(item))) : []
  })
  /** The resolver of one that has to go in order, as it isn't put together in the work folder first; null for none. */
  const inOrder = computed(() => {
    const folder = settings.workFolder
    const most = folder?.use === 'WhenThereIsRoom' ? (mostInWorkFolder(folder) ?? Infinity) : 0
    const one = goingInOrder.value.find((item) => !most || (sizeOf(item) ?? 0) > most)
    return one ? resolverOf(one) : null
  })

  // One that's worked on in the work folder first, as where it goes is no folder of the computer, takes twice its size there while
  // its parts are joined
  const throughWorkFolder = computed(() => {
    const place = placeOf(to.value)
    const isElsewhere = to.value === UPLOAD_LINK || locations.all.some((location) => location.name === place?.name && location.available && !location.abilities.localFolder)
    return isElsewhere ? items.value.filter((item) => resolvers.needsLocalFolder(resolverOf(item))) : []
  })
  watch(
    () => throughWorkFolder.value.length + goingInOrder.value.length > 0,
    (needed) => needed && void settings.loadWorkFolder().catch(() => undefined),
  )
  /** One that may be too large for the work folder: what it's called, what it may need there, and the most there can be; null for none. */
  const tooLargeForWorkFolder = computed(() => {
    const most = settings.workFolder && mostInWorkFolder(settings.workFolder)
    if (!most) return null
    for (const item of throughWorkFolder.value) {
      const state = stateOf(item.reference)
      const needed = 2 * (choiceSize(state?.drafts ?? []) ?? 0)
      if (needed > most) return { name: state?.view?.title || nameOf(item), needed, most }
    }
    return null
  })

  /** How big an item is, as its location says, or what's chosen of what its link holds; null where that isn't known. */
  function sizeOf(item: NewItem): number | null {
    if (item.file) return item.file.size
    const state = stateOf(item.reference)
    return totalSize(itemsBlocks(state?.view).map((block) => chosenSize(block, state!.chosen[block.key] ?? [])))
  }
  const size = computed(() => totalSize(items.value.map(sizeOf)))

  /** What a plugin is missing for, as the catalog finds it, once something couldn't be added for want of one: a link's scheme, or that of the link to upload to. */
  const missing = computed(() => {
    const item = items.value.find((each) => each.problem?.code === 'UnsupportedLink')
    if (!item) return null
    const upload = to.value === UPLOAD_LINK
    const scheme = catalogQueryFor(upload ? uploadTo.value : item.reference)
    return scheme ? { scheme, upload } : null
  })

  // What's to be sent, or why it can't be yet
  function toSend(): { transfers: NewTransfer[] } | { problem: string } {
    if (items.value.length === 0) return { problem: t('transfers.adding.nothingChosen') }
    let destination: string | undefined
    if (to.value === UPLOAD_LINK) {
      const typed = uploadLink(uploadTo.value)
      if ('error' in typed) return { problem: typed.error }
      destination = typed.link
    } else if (to.value !== RULES) {
      if (!to.value) return { problem: desktop.available ? t('transfers.adding.chooseWhere') : t('transfers.adding.chooseWhereServer') }
      destination = to.value
    }
    // A torrent of which no file is chosen, or a playlist of which no video is, has nothing to download
    const none = unchosen()
    if (none) return { problem: t('transfers.adding.chooseSome', { what: translatePlugin(none.pluginId, `jobSettings.${none.block.key}.title`, none.block.title), link: none.link }) }
    return { transfers: planned.value.flatMap((each) => each.transfers.map((transfer) => ({ ...transfer, destination }))) }
  }

  // The transfers are added in one step, however many they are, and closing New before it adds none of them; one opened again
  // starts anew, whatever became of those
  const adding = ref(false)
  let sending: AbortController | null = null

  function close(): void {
    sending?.abort()
    sending = null
    adding.value = false
    open.value = false
    text.value = ''
    items.value = []
    problem.value = null
    chosenTo.value = undefined
    uploadTo.value = ''
    chosenMode.value = undefined
    labels.value = []
    wantsMove.value = false
    resolver.value = undefined
  }

  /** Adds what's in New, closing it once all of it is; says how many transfers were. */
  async function add(): Promise<number> {
    if (adding.value || !take()) return 0
    const asked = toSend()
    if ('problem' in asked) {
      problem.value = asked.problem
      return 0
    }
    const sent = planned.value
    const stopped = (sending = new AbortController()).signal
    adding.value = true
    try {
      // Those of this device get their links now, which last a day without a transfer
      const devices = sent.flatMap(({ item }) => (item.file && item.device ? [item.device] : []))
      const links = await deviceFiles.announce(devices, stopped)
      const linkOf = new Map(devices.map((device, i) => [placeholderOf(device), links[i]!]))
      const results = await transfers.addAll(asked.transfers.map((transfer) => ({ ...transfer, reference: linkOf.get(transfer.reference) ?? transfer.reference })), { writeMode: writeMode.value, labels: labels.value }, stopped)
      asked.transfers.forEach(({ reference }, i) => results[i]!.error && linkOf.has(reference) && deviceFiles.forget(linkOf.get(reference)!))
      const failed = notAdded(sent, results)
      if (failed.length === 0) close()
      else items.value = failed
      return results.filter(({ error }) => !error).length
    } catch (failure) {
      if (!stopped.aborted) problem.value = messageOf(failure)
      return 0
    } finally {
      if (!stopped.aborted) adding.value = false
    }
  }

  // It isn't the next one's to sign in
  watch(() => server.access?.allowed, (allowed) => allowed === false && close())

  return {
    open, started, text, items, problem, to, uploadTo, folders, hasRules, writeMode, labels, canMove, move,
    resolver, resolverNames, takersOf, automaticOf, stateOf, look, isPage, offerOf, ask,
    storing, adding, count, size, missing, inOrder, tooLargeForWorkFolder, fromDevice,
    start, take, addFiles, addFromDevice, switchOpening, remove, typeFor, sizeOf, add, close,
  }
})
