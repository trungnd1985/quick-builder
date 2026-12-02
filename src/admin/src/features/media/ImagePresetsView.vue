<script setup lang="ts">
// 070 US4 (FR-018 to FR-025): a site's image presets. Designers and Administrators add, rename,
// resize, reorder and delete the site's own presets and hide built-in ones; everyone else sees the
// list read-only. Saving replaces the whole list, guarded by its revision: when someone else saved
// first, their list is shown instead of being overwritten (FR-022). Reordering uses Move up and
// Move down buttons, so there is nothing a mouse can do that the keyboard cannot.
import { computed, nextTick, onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute } from 'vue-router'
import { ApiError, mediaApi, type ImagePreset, type ImagePresetList, type OutputFormat } from '../../api/media'
import { MAX_SIDE, MIN_SIDE } from './crop/cropGeometry'

const { t, te } = useI18n()
const route = useRoute()
const siteId = computed(() => String(route.params.siteId))

/** One row being edited; `key` keeps Vue's list stable while rows move. */
interface Row {
  key: string
  preset: ImagePreset
}

const loading = ref(true)
const loadError = ref('')
const revision = ref(0)
const canManage = ref(false)
const rows = ref<Row[]>([])
const saving = ref(false)
const status = ref('')
const error = ref('')
const dirty = ref(false)
let nextKey = 0

const customCount = computed(() => rows.value.filter((r) => r.preset.kind === 'custom').length)

function load(list: ImagePresetList): void {
  revision.value = list.revision
  canManage.value = list.canManage
  rows.value = list.presets.map((preset) => ({ key: `r${nextKey++}`, preset: { ...preset } }))
  dirty.value = false
}

onMounted(async () => {
  try {
    load(await mediaApi.getPresets(siteId.value))
  } catch {
    loadError.value = t('media.presets.error')
  } finally {
    loading.value = false
  }
})

function nameOf(preset: ImagePreset): string {
  return preset.kind === 'builtin' ? t(`media.presets.builtin.${preset.key}`) : preset.name
}

/** The same fold the server uses for clashes: case and accents ignored, spaces trimmed. */
function fold(name: string): string {
  return name.trim().normalize('NFD').replace(/\p{M}+/gu, '').toLowerCase()
}

/** What is wrong with each row, by its key; empty when the list can be saved. */
const problems = computed(() => {
  const found = new Map<string, string>()
  const seen = new Map<string, string>()
  for (const row of rows.value) {
    const name = nameOf(row.preset)
    if (row.preset.kind === 'custom') {
      const p = row.preset
      if (p.name.trim().length === 0) found.set(row.key, t('media.presets.nameRequired'))
      else if (p.name.trim().length > 60) found.set(row.key, t('media.presets.nameTooLong'))
      else if (![p.width, p.height].every((v) => Number.isInteger(v) && v >= MIN_SIDE && v <= MAX_SIDE)) found.set(row.key, t('media.presets.sizeRange'))
    }

    const folded = fold(name)
    if (folded && seen.has(folded) && !found.has(row.key)) {
      found.set(row.key, t('media.presets.nameTaken', { name: seen.get(folded) }))
    } else if (folded && !seen.has(folded)) {
      seen.set(folded, name)
    }
  }
  return found
})

const tooMany = computed(() => customCount.value > 50)
const canSave = computed(() => canManage.value && dirty.value && !saving.value && problems.value.size === 0 && !tooMany.value)

function changed(): void {
  dirty.value = true
  status.value = ''
}

function move(index: number, by: -1 | 1, event: Event): void {
  const target = index + by
  if (target < 0 || target >= rows.value.length) return
  const next = [...rows.value]
  const [row] = next.splice(index, 1)
  next.splice(target, 0, row!)
  rows.value = next
  changed()

  // Focus follows the row that moved, on the same button, so pressing it again keeps moving it.
  const which = (event.currentTarget as HTMLElement).dataset.move
  void nextTick(() => document.querySelector<HTMLElement>(`[data-row="${row!.key}"] [data-move="${which}"]`)?.focus())
}

function toggleHidden(row: Row): void {
  if (row.preset.kind !== 'builtin') return
  row.preset = { ...row.preset, hidden: !row.preset.hidden }
  changed()
}

function update(row: Row, change: Partial<{ name: string; width: number; height: number; format: OutputFormat }>): void {
  if (row.preset.kind !== 'custom') return
  row.preset = { ...row.preset, ...change }
  changed()
}

async function add(): Promise<void> {
  const row: Row = { key: `r${nextKey++}`, preset: { kind: 'custom', id: null, name: '', width: 800, height: 600, format: 'original' } }
  rows.value = [...rows.value, row]
  changed()
  await nextTick()
  document.querySelector<HTMLInputElement>(`[data-row="${row.key}"] input[data-field="name"]`)?.focus()
}

function remove(index: number): void {
  rows.value = rows.value.filter((_, i) => i !== index)
  changed()
}

async function save(): Promise<void> {
  if (!canSave.value) return
  saving.value = true
  error.value = ''
  try {
    load(await mediaApi.savePresets(siteId.value, revision.value, rows.value.map((r) => r.preset)))
    status.value = t('media.presets.saved')
  } catch (caught) {
    if (caught instanceof ApiError && caught.errorCode === 'media.conflict' && caught.problem?.current) {
      load(caught.problem.current as ImagePresetList)
      error.value = t('media.presets.conflict')
    } else {
      const code = caught instanceof ApiError ? caught.errorCode : undefined
      const key = code?.startsWith('media.') ? `media.errors.${code.slice('media.'.length)}` : undefined
      error.value = key && te(key) ? t(key) : t('media.presets.error')
    }
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <section aria-labelledby="presets-heading">
    <header class="page-header">
      <div>
        <h1 id="presets-heading">
          {{ t('media.presets.title') }}
        </h1>
        <p class="subtitle">
          {{ t('media.presets.subtitle') }}
        </p>
      </div>
      <RouterLink :to="{ name: 'site-media', params: { siteId } }">
        {{ t('media.presets.back') }}
      </RouterLink>
    </header>

    <p
      v-if="loading"
      role="status"
    >
      {{ t('media.presets.loading') }}
    </p>
    <p
      v-else-if="loadError"
      class="error"
      role="alert"
    >
      {{ loadError }}
    </p>

    <div
      v-else
      class="card"
    >
      <p
        v-if="!canManage"
        class="notice"
      >
        {{ t('media.presets.readOnly') }}
      </p>

      <table class="presets-table">
        <thead>
          <tr>
            <th scope="col">
              {{ t('media.presets.table.name') }}
            </th>
            <th scope="col">
              {{ t('media.presets.table.size') }}
            </th>
            <th scope="col">
              {{ t('media.presets.table.format') }}
            </th>
            <th scope="col">
              {{ t('media.presets.table.shown') }}
            </th>
            <th
              v-if="canManage"
              scope="col"
            >
              {{ t('media.presets.table.actions') }}
            </th>
          </tr>
        </thead>
        <tbody>
          <tr
            v-for="(row, index) in rows"
            :key="row.key"
            :data-row="row.key"
          >
            <template v-if="row.preset.kind === 'custom' && canManage">
              <td>
                <input
                  type="text"
                  data-field="name"
                  maxlength="60"
                  :aria-label="t('media.presets.name')"
                  :aria-invalid="problems.has(row.key)"
                  :aria-describedby="problems.has(row.key) ? `${row.key}-problem` : undefined"
                  :value="row.preset.name"
                  @input="update(row, { name: ($event.target as HTMLInputElement).value })"
                >
                <p
                  v-if="problems.has(row.key)"
                  :id="`${row.key}-problem`"
                  class="error"
                >
                  {{ problems.get(row.key) }}
                </p>
              </td>
              <td class="presets-table__size">
                <input
                  type="number"
                  inputmode="numeric"
                  min="16"
                  max="8000"
                  :aria-label="t('media.presets.width')"
                  :value="row.preset.width"
                  @input="update(row, { width: Number(($event.target as HTMLInputElement).value) })"
                >
                {{ t('media.presets.by') }}
                <input
                  type="number"
                  inputmode="numeric"
                  min="16"
                  max="8000"
                  :aria-label="t('media.presets.height')"
                  :value="row.preset.height"
                  @input="update(row, { height: Number(($event.target as HTMLInputElement).value) })"
                >
              </td>
              <td>
                <select
                  :aria-label="t('media.presets.format')"
                  :value="row.preset.format"
                  @change="update(row, { format: ($event.target as HTMLSelectElement).value as OutputFormat })"
                >
                  <option
                    v-for="f in (['original', 'jpeg', 'png', 'webp'] as const)"
                    :key="f"
                    :value="f"
                  >
                    {{ t(`media.crop.formats.${f}`) }}
                  </option>
                </select>
              </td>
              <td>—</td>
            </template>

            <template v-else>
              <th scope="row">
                {{ nameOf(row.preset) }}
                <span
                  v-if="row.preset.kind === 'builtin'"
                  class="badge"
                >{{ t('media.presets.builtInLabel') }}</span>
                <p
                  v-if="problems.has(row.key)"
                  class="error"
                >
                  {{ problems.get(row.key) }}
                </p>
              </th>
              <td>{{ t('media.presets.size', { width: row.preset.width, height: row.preset.height }) }}</td>
              <td>{{ t(`media.crop.formats.${row.preset.format}`) }}</td>
              <td>
                <input
                  v-if="row.preset.kind === 'builtin' && canManage"
                  type="checkbox"
                  :checked="!row.preset.hidden"
                  :aria-label="row.preset.hidden ? t('media.presets.show', { name: nameOf(row.preset) }) : t('media.presets.hide', { name: nameOf(row.preset) })"
                  @change="toggleHidden(row)"
                >
                <template v-else>
                  {{ row.preset.kind === 'builtin' && row.preset.hidden ? t('media.presets.hidden') : t('media.presets.shownMark') }}
                </template>
              </td>
            </template>

            <td
              v-if="canManage"
              class="presets-table__actions"
            >
              <button
                type="button"
                data-move="up"
                :disabled="index === 0"
                :aria-label="t('media.presets.moveUp', { name: nameOf(row.preset) || '…' })"
                @click="move(index, -1, $event)"
              >
                {{ t('media.presets.icons.up') }}
              </button>
              <button
                type="button"
                data-move="down"
                :disabled="index === rows.length - 1"
                :aria-label="t('media.presets.moveDown', { name: nameOf(row.preset) || '…' })"
                @click="move(index, 1, $event)"
              >
                {{ t('media.presets.icons.down') }}
              </button>
              <button
                v-if="row.preset.kind === 'custom'"
                type="button"
                :aria-label="t('media.presets.delete', { name: nameOf(row.preset) || '…' })"
                @click="remove(index)"
              >
                {{ t('media.presets.icons.delete') }}
              </button>
            </td>
          </tr>
        </tbody>
      </table>

      <template v-if="canManage">
        <p class="help">
          {{ t('media.presets.deleteNote') }}
        </p>
        <p
          v-if="tooMany"
          class="error"
        >
          {{ t('media.presets.limit') }}
        </p>
        <div class="actions">
          <button
            type="button"
            :disabled="customCount >= 50"
            @click="add"
          >
            {{ t('media.presets.add') }}
          </button>
          <button
            type="button"
            class="primary"
            :disabled="!canSave"
            @click="save"
          >
            {{ saving ? t('media.presets.saving') : t('media.presets.save') }}
          </button>
        </div>
      </template>

      <p
        v-if="dirty && canManage"
        class="help"
      >
        {{ t('media.presets.unsaved') }}
      </p>
      <p
        role="status"
        class="visually-hidden-when-empty"
      >
        {{ status }}
      </p>
      <p
        v-if="error"
        class="error"
        role="alert"
      >
        {{ error }}
      </p>
    </div>
  </section>
</template>

<style scoped>
.presets-table {
  width: 100%;
  border-collapse: collapse;
}

.presets-table th,
.presets-table td {
  padding: 0.4rem 0.5rem;
  text-align: left;
  vertical-align: top;
}

.presets-table__size input {
  width: 6rem;
}

.presets-table__actions {
  white-space: nowrap;
}

.badge {
  margin-left: 0.5rem;
  font-size: 0.875rem;
  font-weight: normal;
  color: var(--text-muted);
}
</style>
