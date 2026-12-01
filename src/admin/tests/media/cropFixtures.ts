// Shared by the 070 crop specs: an image, a site's preset list, and a fetch stand-in that answers
// the crop and preset calls with scripted responses.
import { vi } from 'vitest'
import type { CropResult, ImagePreset, ImagePresetList, MediaFile } from '../../src/api/media'

export const SITE = '11111111-1111-1111-1111-111111111111'

export function imageFile(overrides: Partial<MediaFile> = {}): MediaFile {
  return {
    id: '22222222-2222-2222-2222-222222222222',
    siteId: SITE,
    fileName: 'team.jpg',
    contentType: 'image/jpeg',
    sizeBytes: 1000,
    uploadedAtUtc: '2026-11-29T10:00:00Z',
    uploadedBy: { id: 'u1', displayName: 'Uploader' },
    publicPath: '/_media/x.jpg',
    available: true,
    canDelete: true,
    folderId: null,
    altText: 'Our team',
    width: 4000,
    height: 3000,
    contentVersion: 1,
    metadataState: 'recorded',
    replacedAtUtc: null,
    replacedBy: null,
    variants: [
      { width: 960, path: '/v/960' },
      { width: 1920, path: '/v/1920' },
      { width: 2560, path: '/v/2560' },
    ],
    thumbnailPath: '/thumb',
    usage: { places: 0, draftPlaces: 0, livePlaces: 0, historyOnlyPlaces: 0, inLiveUse: false },
    canReplace: true,
    canCrop: true,
    derivation: null,
    ...overrides,
  }
}

export const builtIns: ImagePreset[] = [
  { kind: 'builtin', key: 'banner', hidden: false, width: 1920, height: 600, format: 'original' },
  { kind: 'builtin', key: 'social', hidden: false, width: 1200, height: 630, format: 'jpeg' },
  { kind: 'builtin', key: 'square', hidden: false, width: 1080, height: 1080, format: 'original' },
  { kind: 'builtin', key: 'portrait', hidden: false, width: 1080, height: 1920, format: 'original' },
  { kind: 'builtin', key: 'card', hidden: false, width: 800, height: 600, format: 'original' },
  { kind: 'builtin', key: 'thumbnail', hidden: false, width: 400, height: 400, format: 'original' },
]

export function presetList(overrides: Partial<ImagePresetList> = {}): ImagePresetList {
  return { revision: 0, canManage: true, presets: builtIns.map((p) => ({ ...p })), ...overrides }
}

export function cropResult(overrides: Partial<CropResult> = {}): CropResult {
  return {
    ...imageFile({ id: '33333333-3333-3333-3333-333333333333', fileName: 'team-banner-hero-1920x600.jpg', width: 1920, height: 600 }),
    enlarged: false,
    reducedFrom: null,
    placedAtTopLevel: false,
    ...overrides,
  }
}

export interface Call {
  url: string
  method: string
  body?: Record<string, unknown>
}

export type Reply = { status: number; body?: unknown; headers?: Record<string, string> }

/**
 * Answers GET image-presets with `presets` (or each of a sequence), crop POSTs with the next of
 * `crops`, and preset PUTs with the next of `saves`.
 */
export function stubFetch(options: { presets?: ImagePresetList | ImagePresetList[]; crops?: Reply[]; saves?: Reply[] } = {}): Call[] {
  const calls: Call[] = []
  const lists = Array.isArray(options.presets) ? [...options.presets] : [options.presets ?? presetList()]
  const crops = [...(options.crops ?? [])]
  const saves = [...(options.saves ?? [])]

  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    const method = (init?.method ?? 'GET').toUpperCase()
    calls.push({ url, method, body: init?.body ? JSON.parse(String(init.body)) : undefined })

    let reply: Reply
    if (url.includes('/image-presets') && method === 'GET') {
      reply = { status: 200, body: lists.length > 1 ? lists.shift() : lists[0] }
    } else if (url.includes('/image-presets') && method === 'PUT') {
      reply = saves.shift() ?? { status: 200, body: presetList({ revision: 1 }) }
    } else if (url.includes('/crops')) {
      reply = crops.shift() ?? { status: 201, body: cropResult() }
    } else {
      reply = { status: 200, body: imageFile() }
    }

    return {
      ok: reply.status >= 200 && reply.status < 300,
      status: reply.status,
      statusText: '',
      headers: { get: (name: string) => reply.headers?.[name] ?? null },
      text: async () => JSON.stringify(reply.body ?? {}),
      json: async () => reply.body,
    }
  }))

  return calls
}

export const problem = (status: number, errorCode: string, extra: Record<string, unknown> = {}): Reply => ({
  status,
  body: { title: 'x', status, errorCode, ...extra },
})

/** A stand-in XMLHttpRequest: each upload answers with the next scripted file. */
export class FakeXhr {
  static replies: { status: number; body: unknown }[] = []
  status = 0
  statusText = ''
  responseText = ''
  withCredentials = false
  upload = { onprogress: null as ((e: { lengthComputable: boolean; loaded: number; total: number }) => void) | null }
  onload: (() => void) | null = null
  onerror: (() => void) | null = null
  onabort: (() => void) | null = null
  open(): void {}
  setRequestHeader(): void {}
  getResponseHeader(): string | null {
    return null
  }
  send(): void {
    const reply = FakeXhr.replies.shift() ?? { status: 201, body: imageFile() }
    setTimeout(() => {
      this.status = reply.status
      this.responseText = JSON.stringify(reply.body)
      this.onload?.()
    }, 0)
  }
}

/** Chooses files in a file input the way a member does. */
export async function chooseFiles(input: HTMLInputElement, names: string[]): Promise<void> {
  const files = names.map((name) => new File(['x'], name, { type: name.endsWith('.pdf') ? 'application/pdf' : 'image/jpeg' }))
  Object.defineProperty(input, 'files', { value: files, configurable: true })
  input.dispatchEvent(new Event('change'))
}
