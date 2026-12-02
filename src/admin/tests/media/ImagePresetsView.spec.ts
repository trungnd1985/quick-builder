import { afterEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { createI18n } from 'vue-i18n'
import { createMemoryHistory, createRouter } from 'vue-router'
import axe from 'axe-core'
import ImagePresetsView from '../../src/features/media/ImagePresetsView.vue'
import en from '../../src/i18n/en.json'
import { SITE, presetList, problem, stubFetch, type Call } from './cropFixtures'

// 070 US4 (tasks T050): the site's presets screen — editing, hiding, reordering by keyboard,
// validation that mirrors the server's, saving with the revision, a conflict showing the other
// member's list, and read-only for members who may not manage presets. Names are text.

const i18n = createI18n({ legacy: false, locale: 'en', fallbackLocale: 'en', messages: { en } })

async function show() {
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/sites/:siteId/media/presets', name: 'site-media-presets', component: ImagePresetsView },
      { path: '/sites/:siteId/media', name: 'site-media', component: { template: '<div />' } },
    ],
  })
  await router.push(`/sites/${SITE}/media/presets`)
  await router.isReady()
  const view = render(ImagePresetsView, { global: { plugins: [i18n, router] } })
  await screen.findByRole('table')
  return view
}

const saves = (calls: Call[]) => calls.filter((c) => c.method === 'PUT')
const rowNames = () => screen.getAllByRole('row').slice(1).map((r) => {
  const input = r.querySelector('input[data-field="name"]') as HTMLInputElement | null
  return input ? input.value : within(r).getByRole('rowheader').textContent!.replace('Built-in', '').trim()
})

afterEach(() => {
  vi.unstubAllGlobals()
})

describe('ImagePresetsView', () => {
  it('lists built-ins by their translated names, in order', async () => {
    stubFetch()
    await show()
    expect(rowNames()).toEqual(['Banner / hero', 'Social share', 'Square', 'Portrait / story', 'Card', 'Thumbnail'])
  })

  it('adds, renames, hides, reorders and saves with the revision', async () => {
    const calls = stubFetch({ saves: [{ status: 200, body: presetList({ revision: 1 }) }] })
    await show()

    await fireEvent.click(screen.getByRole('button', { name: 'Add a preset' }))
    const name = screen.getByLabelText('Name') as HTMLInputElement
    await waitFor(() => expect(document.activeElement).toBe(name))
    await fireEvent.update(name, 'Product')
    await fireEvent.update(screen.getByLabelText('Width (px)'), '800')
    await fireEvent.update(screen.getByLabelText('Height (px)'), '800')
    await fireEvent.click(screen.getByLabelText('Hide Portrait / story'))
    await fireEvent.click(screen.getByRole('button', { name: 'Move Product up' }))

    expect(rowNames().slice(-2)).toEqual(['Product', 'Thumbnail'])
    await fireEvent.click(screen.getByRole('button', { name: 'Save presets' }))

    await waitFor(() => expect(saves(calls)).toHaveLength(1))
    const body = saves(calls)[0]!.body!
    expect(body.expectedRevision).toBe(0)
    const presets = body.presets as Record<string, unknown>[]
    expect(presets.at(-2)).toEqual({ kind: 'custom', id: null, name: 'Product', width: 800, height: 800, format: 'original' })
    expect(presets.find((p) => p.key === 'portrait')).toEqual({ kind: 'builtin', key: 'portrait', hidden: true })
    await screen.findByText('The presets were saved.')
  })

  it('keeps focus on the move button so the row can keep moving', async () => {
    stubFetch()
    await show()
    const down = screen.getByRole('button', { name: 'Move Banner / hero down' })
    down.focus()
    await fireEvent.click(down)
    await waitFor(() => expect(document.activeElement?.getAttribute('aria-label')).toBe('Move Banner / hero down'))
    expect(rowNames().slice(0, 2)).toEqual(['Social share', 'Banner / hero'])
  })

  it('checks names and sizes as the server does, before saving', async () => {
    stubFetch()
    await show()
    await fireEvent.click(screen.getByRole('button', { name: 'Add a preset' }))
    const save = screen.getByRole('button', { name: 'Save presets' }) as HTMLButtonElement

    expect(screen.getByText('Enter a name.')).toBeTruthy()
    expect(save.disabled).toBe(true)

    await fireEvent.update(screen.getByLabelText('Name'), 'square ')
    expect(screen.getByText('This name is already used by Square.')).toBeTruthy()

    await fireEvent.update(screen.getByLabelText('Name'), 'Product')
    await fireEvent.update(screen.getByLabelText('Width (px)'), '9000')
    expect(screen.getByText('Use whole numbers from 16 to 8,000.')).toBeTruthy()
    expect(save.disabled).toBe(true)

    await fireEvent.update(screen.getByLabelText('Width (px)'), '800')
    expect(save.disabled).toBe(false)
  })

  it('shows the other member\'s list when they saved first', async () => {
    const theirs = presetList({
      revision: 3,
      presets: [...presetList().presets, { kind: 'custom', id: 'p1', name: 'Theirs', width: 500, height: 500, format: 'original' }],
    })
    stubFetch({ saves: [problem(409, 'media.conflict', { current: theirs })] })
    await show()
    await fireEvent.click(screen.getByLabelText('Hide Card'))
    await fireEvent.click(screen.getByRole('button', { name: 'Save presets' }))

    await screen.findByText('Someone else changed the presets meanwhile. Their version is shown; make your changes again.')
    expect(rowNames()).toContain('Theirs')
    expect((screen.getByLabelText('Hide Card') as HTMLInputElement).checked).toBe(true)
  })

  it('is read-only for members who may not manage presets, names as text', async () => {
    stubFetch({ presets: presetList({ canManage: false, presets: [...presetList().presets, { kind: 'custom', id: 'p1', name: '<b>Odd</b>', width: 500, height: 500, format: 'png' }] }) })
    await show()

    expect(screen.getByText('Only Designers and Administrators can change the presets.')).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Save presets' })).toBeNull()
    expect(screen.queryByRole('textbox')).toBeNull()
    expect(screen.getByText('<b>Odd</b>')).toBeTruthy()
    expect(document.querySelector('td b, th b')).toBeNull()
  })

  it('has no accessibility violations', async () => {
    stubFetch()
    const { container } = await show()
    await fireEvent.click(screen.getByRole('button', { name: 'Add a preset' }))
    expect((await axe.run(container)).violations).toEqual([])
  })
})
