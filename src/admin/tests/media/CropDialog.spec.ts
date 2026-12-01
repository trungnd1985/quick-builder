import { afterEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, render, screen, waitFor } from '@testing-library/vue'
import { createI18n } from 'vue-i18n'
import axe from 'axe-core'
import CropDialog from '../../src/features/media/crop/CropDialog.vue'
import type { CropResult, Derivation } from '../../src/api/media'
import en from '../../src/i18n/en.json'
import { SITE, cropResult, imageFile, presetList, problem, stubFetch, type Call } from './cropFixtures'

// 070 US1 and US3 (tasks T028, T045): the dialog's presets and modes, the size and small-area rules,
// formats, names and alternative text, saving with one attempt id per unchanged save, and refusals.

const i18n = createI18n({ legacy: false, locale: 'en', fallbackLocale: 'en', messages: { en } })

function open(props: Partial<{ file: ReturnType<typeof imageFile>; again: Derivation | null }> = {}) {
  const saved: CropResult[] = []
  const opened: CropResult[] = []
  const view = render(CropDialog, {
    props: { siteId: SITE, file: props.file ?? imageFile(), again: props.again ?? null, onSaved: (r: CropResult) => saved.push(r), onOpen: (r: CropResult) => opened.push(r) },
    global: { plugins: [i18n] },
  })
  return { ...view, saved, opened }
}

const cropCalls = (calls: Call[]) => calls.filter((c) => c.url.includes('/crops'))
const nameField = () => screen.getByLabelText('File name') as HTMLInputElement
/** Waits until the site's presets have loaded and the first one is chosen. */
async function ready(): Promise<void> {
  await waitFor(() => expect(nameField().value).not.toBe(''))
}

const save = () => fireEvent.click(screen.getByRole('button', { name: /Save as new file|Try again/ }))

afterEach(() => {
  vi.unstubAllGlobals()
})

describe('CropDialog, presets (US1)', () => {
  it('lists the shown presets in order and starts with the first, fitted and centred', async () => {
    stubFetch({ presets: presetList({ presets: presetList().presets.map((p) => (p.kind === 'builtin' && p.key === 'portrait' ? { ...p, hidden: true } : p)) }) })
    open()

    const select = (await screen.findByLabelText('Presets')) as HTMLSelectElement
    await waitFor(() => expect(select.options).toHaveLength(5))
    expect(Array.from(select.options).map((o) => o.textContent?.trim())).toEqual([
      'Banner / hero (1920 × 600)', 'Social share (1200 × 630)', 'Square (1080 × 1080)', 'Card (800 × 600)', 'Thumbnail (400 × 400)',
    ])
    expect(screen.getByText('Result: 1920 × 600 px')).toBeTruthy()
    expect((screen.getByLabelText('Y') as HTMLInputElement).value).toBe('875')
    expect((screen.getByLabelText('Height') as HTMLInputElement).value).toBe('1250')
  })

  it('suggests a name from the original, the preset and the size, and keeps an edited one', async () => {
    stubFetch()
    open()
    await waitFor(() => expect(nameField().value).toBe('team-banner-hero-1920x600.jpg'))

    await fireEvent.update(screen.getByLabelText('Presets'), 'square')
    expect(nameField().value).toBe('team-square-1080x1080.jpg')

    await fireEvent.update(nameField(), 'hero.jpg')
    await fireEvent.update(screen.getByLabelText('Presets'), 'card')
    expect(nameField().value).toBe('hero.jpg')
  })

  it('pre-fills the alternative text from the original', async () => {
    stubFetch()
    open()
    expect((await screen.findByLabelText('Alternative text') as HTMLTextAreaElement).value).toBe('Our team')
  })

  it('warns when the area is too small and offers to enlarge', async () => {
    stubFetch()
    open({ file: imageFile({ fileName: 'logo.png', contentType: 'image/png', width: 600, height: 600, variants: [] }) })
    await ready()
    await fireEvent.update(screen.getByLabelText('Presets'), 'square')

    expect(screen.getByText(/This area is 600 × 600 px. The result will be 600 × 600 px, not 1080 × 1080 px/)).toBeTruthy()
    expect(screen.getByText('Result: 600 × 600 px')).toBeTruthy()

    await fireEvent.click(screen.getByLabelText('Enlarge to exact size'))
    expect(screen.getByText('Enlarging may make the image look soft or blurry.')).toBeTruthy()
    expect(screen.getByText('Result: 1080 × 1080 px')).toBeTruthy()
  })

  it('saves the request the server expects and reports the new file', async () => {
    const calls = stubFetch({ crops: [{ status: 201, body: cropResult() }] })
    const view = open()
    await waitFor(() => expect(nameField().value).toBe('team-banner-hero-1920x600.jpg'))

    await save()

    await screen.findByText('team-banner-hero-1920x600.jpg was saved.')
    const body = cropCalls(calls)[0]!.body!
    expect(body).toMatchObject({
      expectedContentVersion: 1,
      area: { x: 0, y: 875, width: 4000, height: 1250 },
      target: { preset: 'banner' },
      enlarge: false,
      format: 'original',
      fileName: 'team-banner-hero-1920x600.jpg',
      altText: 'Our team',
    })
    expect(typeof body.attemptId).toBe('string')
    expect(view.saved).toHaveLength(1)

    await fireEvent.click(screen.getByRole('button', { name: 'Open team-banner-hero-1920x600.jpg' }))
    expect(view.opened).toHaveLength(1)
  })

  it('says when the folder was gone and the file went to the top level', async () => {
    stubFetch({ crops: [{ status: 201, body: cropResult({ placedAtTopLevel: true }) }] })
    open()
    await waitFor(() => expect(nameField().value).not.toBe(''))
    await save()
    await screen.findByText(/The folder no longer exists, so team-banner-hero-1920x600.jpg was saved at the top level./)
  })

  it('retries a busy save with the same attempt, and makes a new one when anything changes', async () => {
    const calls = stubFetch({ crops: [problem(503, 'media.busy'), problem(503, 'media.busy'), { status: 201, body: cropResult() }] })
    open()
    await waitFor(() => expect(nameField().value).not.toBe(''))

    await save()
    await screen.findByText('The server is busy with other images. Your crop is kept: try again.')
    await save()
    await waitFor(() => expect(cropCalls(calls)).toHaveLength(2))
    expect(cropCalls(calls)[1]!.body!.attemptId).toBe(cropCalls(calls)[0]!.body!.attemptId)

    await fireEvent.keyDown(screen.getByRole('group', { name: 'Crop frame' }), { key: 'ArrowDown' })
    await save()
    await waitFor(() => expect(cropCalls(calls)).toHaveLength(3))
    expect(cropCalls(calls)[2]!.body!.attemptId).not.toBe(cropCalls(calls)[1]!.body!.attemptId)
  })

  it('says when the image changed or is gone', async () => {
    stubFetch({ crops: [problem(409, 'media.conflict'), problem(404, 'media.not_found')] })
    open()
    await waitFor(() => expect(nameField().value).not.toBe(''))

    await save()
    await screen.findByText('This image changed while you were cropping it. Reopen it to crop the current version.')
    await save()
    await screen.findByText('This image is no longer in the library.')
  })

  it('has no accessibility violations', async () => {
    stubFetch()
    const { container } = open()
    await screen.findByLabelText('Presets')
    expect((await axe.run(container)).violations).toEqual([])
  })
})

describe('CropDialog, custom sizes, free crops and formats (US3)', () => {
  it('locks the frame to a custom size and refuses sizes out of range', async () => {
    const calls = stubFetch()
    open()
    await fireEvent.click(await screen.findByLabelText('Custom size'))

    await fireEvent.update(screen.getByLabelText('Width (px)'), '728')
    await fireEvent.update(screen.getByLabelText('Height (px)'), '90')
    expect(screen.getByText('Result: 728 × 90 px')).toBeTruthy()
    expect(nameField().value).toBe('team-crop-728x90.jpg')

    await fireEvent.update(screen.getByLabelText('Width (px)'), '9000')
    expect((screen.getByLabelText('Width (px)') as HTMLInputElement).getAttribute('aria-invalid')).toBe('true')
    expect((screen.getByRole('button', { name: 'Save as new file' }) as HTMLButtonElement).disabled).toBe(true)

    await fireEvent.update(screen.getByLabelText('Width (px)'), '728')
    await save()
    await waitFor(() => expect(cropCalls(calls)).toHaveLength(1))
    expect(cropCalls(calls)[0]!.body!.target).toEqual({ width: 728, height: 90 })
  })

  it('frees the frame for a free crop, the result being the area', async () => {
    const calls = stubFetch()
    open()
    await fireEvent.click(await screen.findByLabelText('Free crop'))

    const width = screen.getByLabelText('Width') as HTMLInputElement
    width.value = '2000'
    await fireEvent.change(width)
    const height = screen.getByLabelText('Height') as HTMLInputElement
    height.value = '1500'
    await fireEvent.change(height)

    expect(screen.getByText('Result: 2000 × 1500 px')).toBeTruthy()
    await save()
    await waitFor(() => expect(cropCalls(calls)).toHaveLength(1))
    expect(cropCalls(calls)[0]!.body!.target).toEqual({ free: true })
  })

  it('takes the preset\'s default format, and follows the chosen one in the name', async () => {
    stubFetch()
    open()
    await ready()
    const formatSelect = screen.getByLabelText('Format') as HTMLSelectElement
    await fireEvent.update(screen.getByLabelText('Presets'), 'social')
    expect(formatSelect.value).toBe('jpeg')

    await fireEvent.update(formatSelect, 'webp')
    expect(nameField().value).toBe('team-social-share-1200x630.webp')
  })

  it('warns that JPEG flattens transparency', async () => {
    stubFetch()
    open({ file: imageFile({ fileName: 'logo.png', contentType: 'image/png', width: 800, height: 400 }) })
    await ready()
    await fireEvent.update(screen.getByLabelText('Format'), 'jpeg')
    expect(screen.getByText('JPEG has no transparency: transparent areas will become white.')).toBeTruthy()
    expect(nameField().value).toMatch(/\.jpg$/)
  })

  it('opens in Custom size when every preset is hidden', async () => {
    stubFetch({ presets: presetList({ presets: presetList().presets.map((p) => ({ ...p, hidden: true })) }) })
    open()
    await waitFor(() => expect((screen.getByLabelText('Custom size') as HTMLInputElement).checked).toBe(true))
    expect((screen.getByLabelText('Preset') as HTMLInputElement).disabled).toBe(true)
  })
})

describe('CropDialog, crop again (FR-013a)', () => {
  const recipe: Derivation = {
    source: { id: 's', fileName: 'team.jpg' },
    sourceContentVersion: 1,
    sourceWidth: 4000,
    sourceHeight: 3000,
    preset: { key: 'banner', id: null, name: null },
    area: { x: 0, y: 900, width: 4000, height: 1250 },
    target: { width: 1920, height: 600 },
    enlarged: false,
    format: 'webp',
  }

  it('reopens the same preset, frame and format over an unchanged original', async () => {
    stubFetch()
    open({ again: recipe })
    await waitFor(() => expect((screen.getByLabelText('Presets') as HTMLSelectElement).value).toBe('banner'))
    expect((screen.getByLabelText('Y') as HTMLInputElement).value).toBe('900')
    expect((screen.getByLabelText('Format') as HTMLSelectElement).value).toBe('webp')
    expect(screen.queryByText(/the frame was adjusted/)).toBeNull()
  })

  it('scales the frame to an original that changed size, and says so', async () => {
    stubFetch()
    open({ file: imageFile({ width: 3000, height: 2000, contentVersion: 2 }), again: recipe })
    await screen.findByText('The original changed size since this crop, so the frame was adjusted to the new image.')
    expect((screen.getByLabelText('Width') as HTMLInputElement).value).toBe('3000')
    expect((screen.getByLabelText('Y') as HTMLInputElement).value).toBe('600')
  })

  it('uses the old size as a custom size when the preset is gone or changed', async () => {
    stubFetch({ presets: presetList({ presets: presetList().presets.map((p) => (p.kind === 'builtin' && p.key === 'banner' ? { ...p, hidden: true } : p)) }) })
    open({ again: recipe })
    await screen.findByText('The preset used before has changed or is gone, so its old size is used as a custom size.')
    expect((screen.getByLabelText('Custom size') as HTMLInputElement).checked).toBe(true)
    expect((screen.getByLabelText('Width (px)') as HTMLInputElement).value).toBe('1920')
  })
})

describe('CropDialog, saving a custom size as a site preset (US4)', () => {
  it('is offered only to members who manage presets', async () => {
    stubFetch({ presets: presetList({ canManage: false }) })
    open()
    await ready()
    await fireEvent.click(screen.getByLabelText('Custom size'))
    expect(screen.queryByRole('button', { name: 'Save as site preset' })).toBeNull()
  })

  it('adds the size to the site\'s list and selects it', async () => {
    const saved = presetList({
      revision: 1,
      presets: [...presetList().presets, { kind: 'custom', id: 'new-id', name: 'Ad slot', width: 728, height: 90, format: 'original' }],
    })
    const calls = stubFetch({ saves: [{ status: 200, body: saved }] })
    open()
    await ready()
    await fireEvent.click(screen.getByLabelText('Custom size'))
    await fireEvent.update(screen.getByLabelText('Width (px)'), '728')
    await fireEvent.update(screen.getByLabelText('Height (px)'), '90')

    await fireEvent.click(screen.getByRole('button', { name: 'Save as site preset' }))
    await fireEvent.update(screen.getByLabelText('Preset name'), 'Ad slot')
    await fireEvent.click(screen.getByRole('button', { name: 'Add preset' }))

    await screen.findByText('“Ad slot” was added to the site’s presets.')
    const put = calls.find((c) => c.method === 'PUT')!
    expect(put.body!.expectedRevision).toBe(0)
    expect((put.body!.presets as unknown[]).at(-1)).toEqual({ kind: 'custom', id: null, name: 'Ad slot', width: 728, height: 90, format: 'original' })
    expect((screen.getByLabelText('Presets') as HTMLSelectElement).value).toBe('new-id')
  })

  it('reloads the list when someone else changed it meanwhile', async () => {
    const calls = stubFetch({ saves: [problem(409, 'media.conflict')] })
    open()
    await ready()
    await fireEvent.click(screen.getByLabelText('Custom size'))
    await fireEvent.click(screen.getByRole('button', { name: 'Save as site preset' }))
    await fireEvent.update(screen.getByLabelText('Preset name'), 'Ad slot')
    await fireEvent.click(screen.getByRole('button', { name: 'Add preset' }))

    await screen.findByText('The presets changed meanwhile. The list was reloaded; try again.')
    expect(calls.filter((c) => c.method === 'GET' && c.url.includes('/image-presets'))).toHaveLength(2)
  })
})
