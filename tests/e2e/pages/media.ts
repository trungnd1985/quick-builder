// A site's media library (screen `media`; FR-012), its crop dialog (screen `crop`) and its image
// presets (screen `media-presets`; 070).
import { expect, type Page } from '@playwright/test'
import type { Scan, TestSite } from '../fixtures/index.js'
import { Screen } from './screen.js'

/** The crop and resize dialog (070 US1–US3). */
export class CropDialog {
  constructor(
    private readonly page: Page,
    private readonly scan: Scan,
  ) {}

  get dialog() {
    return this.page.getByRole('dialog', { name: /^Crop and resize / })
  }

  get frame() {
    return this.dialog.getByRole('group', { name: 'Crop frame' })
  }

  /** Waits until the presets are in and the frame can be used, then scans the dialog. */
  async waitLoaded(): Promise<void> {
    await expect(this.frame).toBeVisible()
    await expect(this.dialog.getByLabel('File name')).not.toHaveValue('')
    await this.scan('crop')
  }
}

/** A site's image presets (070 US4). */
export class ImagePresetsScreen extends Screen {
  async waitLoaded(): Promise<void> {
    await expect(this.page.getByRole('heading', { level: 1, name: 'Image presets' })).toBeVisible()
    await expect(this.page.getByRole('table')).toBeVisible()
    await this.scan('media-presets')
  }

  async open(site: TestSite): Promise<void> {
    await this.page.goto(this.admin(`sites/${site.id}/media/presets`))
    await this.waitLoaded()
  }
}

export class MediaScreen extends Screen {
  async waitLoaded(): Promise<void> {
    await expect(this.page.getByRole('heading', { level: 1, name: /^Media — / })).toBeVisible()
    await expect(this.page.getByText('Loading media…')).toBeHidden()
    await this.scan('media')
  }

  async open(site: TestSite): Promise<void> {
    await this.page.goto(this.admin(`sites/${site.id}/media`))
    await this.waitLoaded()
  }

  /** Uploads through the file chooser, as a member does with "Choose files". */
  async upload(filePath: string, fileName: string): Promise<void> {
    const chooser = this.page.waitForEvent('filechooser')
    await this.page.getByRole('button', { name: 'Choose files' }).click()
    await (await chooser).setFiles(filePath)
    await expect(this.page.getByText(`${fileName}: uploaded`)).toBeVisible()
  }
}
