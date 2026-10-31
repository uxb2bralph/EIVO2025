<!--
  SplitBookletsDialog.vue — 配號區間「本組數分割」對話框。
  對應 WebHome Views/InvoiceNo/Module/SplitBooklets.cshtml：
  選擇「保留本數」或「分割本數」並輸入本數（> 0 且 < 本組數），自原區間切出另一新區間（接在原區間之後）。
  成功後 emit('done')，由父層重新查詢；取消 / 關閉 emit('close')。
-->
<script setup lang="ts">
import { computed, ref } from 'vue'
import type { InvoiceNoIntervalDatatable } from '@/services/invoice-no-interval-api'
import { splitBooklets, type SplitBookletsMode } from '@/services/invoice-no-interval-split-api'
import { padInvoiceNo } from '@/composables/useInvoiceNoIntervalIndex'

const props = defineProps<{ row: InvoiceNoIntervalDatatable }>()
const emit = defineEmits<{ close: []; done: [] }>()

const splitMode = ref<SplitBookletsMode>(0)
const parts = ref<number | null>(null)
const saving = ref(false)
const error = ref('')

const booklets = computed(() => Math.floor((props.row.endNo - props.row.startNo + 1) / 50))

const valid = computed(
  () => parts.value != null && Number.isInteger(parts.value) && parts.value > 0 && parts.value < booklets.value,
)

/** 切割後兩段預覽 */
const preview = computed(() => {
  if (!valid.value) return null
  const keep = splitMode.value === 0 ? parts.value! : booklets.value - parts.value!
  const cutpoint = props.row.startNo + keep * 50 - 1
  return {
    original: `${padInvoiceNo(props.row.startNo)} ~ ${padInvoiceNo(cutpoint)}（${keep} 本）`,
    created: `${padInvoiceNo(cutpoint + 1)} ~ ${padInvoiceNo(props.row.endNo)}（${Math.floor((props.row.endNo - cutpoint) / 50)} 本）`,
  }
})

async function submit() {
  if (!valid.value) {
    error.value = `本數必須大於0且小於本組數(${booklets.value})!!`
    return
  }
  saving.value = true
  error.value = ''
  try {
    const res = await splitBooklets(props.row.intervalId, splitMode.value, parts.value!)
    if (res.success) {
      emit('done')
    } else {
      error.value = res.errors?.length ? res.errors.join('\n') : res.message || '分割失敗'
    }
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <div class="modal-backdrop" @click.self="!saving && emit('close')">
    <div class="modal-box">
      <div class="modal-header">
        <h3>本組數分割</h3>
        <button class="btn ghost sm" :disabled="saving" @click="emit('close')">✕</button>
      </div>
      <div class="modal-body">
        <p class="interval-info">
          {{ row.trackCode }} {{ padInvoiceNo(row.startNo) }} ~ {{ padInvoiceNo(row.endNo) }}（共 {{ booklets }} 本）
        </p>

        <div class="form-row">
          <label class="row-label">分割方式</label>
          <label class="check-inline">
            <input v-model="splitMode" type="radio" :value="0" :disabled="saving" /> 保留本數
          </label>
          <label class="check-inline">
            <input v-model="splitMode" type="radio" :value="1" :disabled="saving" /> 分割本數
          </label>
        </div>

        <div class="form-row">
          <label class="row-label">本數</label>
          <input
            v-model.number="parts"
            type="number"
            class="form-control num"
            min="1"
            :max="booklets - 1"
            :disabled="saving"
            @keyup.enter="submit"
          />
          <span class="hint">1 ~ {{ booklets - 1 }}</span>
        </div>

        <div v-if="preview" class="preview">
          <div>原區間：{{ preview.original }}</div>
          <div>新區間：{{ preview.created }}</div>
        </div>

        <div v-if="error" class="alert-error">{{ error }}</div>

        <div class="modal-actions">
          <button class="btn ghost" :disabled="saving" @click="emit('close')">取消</button>
          <button class="btn primary" :disabled="saving || !valid" @click="submit">
            {{ saving ? '處理中…' : '確定' }}
          </button>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.modal-backdrop {
  position: fixed; inset: 0; z-index: 50;
  background: rgba(0, 0, 0, 0.5);
  display: flex; align-items: center; justify-content: center;
}
.modal-box {
  width: min(520px, 92vw);
  background: var(--color-surface);
  border: 1px solid var(--color-border);
  border-radius: 0.75rem;
  padding: 1.25rem 1.5rem;
  box-shadow: 0 12px 32px rgba(0, 0, 0, 0.35);
}
.modal-header { display: flex; align-items: center; justify-content: space-between; margin-bottom: 1rem; }
.modal-header h3 { margin: 0; font-size: 1.1rem; color: var(--color-text); }
.interval-info { margin: 0 0 1rem; color: var(--color-text); font-size: 0.9rem; }
.form-row { display: flex; align-items: center; gap: 0.75rem; margin-bottom: 0.85rem; }
.row-label { width: 5rem; font-size: 0.85rem; font-weight: 500; color: var(--color-muted); }
.check-inline { display: flex; align-items: center; gap: 0.3rem; color: var(--color-text); font-size: 0.9rem; }
.form-control.num { width: 8.5rem; }
.hint { color: var(--color-muted); font-size: 0.8rem; }
.preview {
  margin: 0.25rem 0 0.85rem; padding: 0.6rem 0.8rem;
  border: 1px dashed var(--color-border); border-radius: 0.4rem;
  color: var(--color-text); font-size: 0.85rem; line-height: 1.6;
}
.alert-error { color: #ff8585; margin-bottom: 0.85rem; white-space: pre-line; }
.modal-actions { display: flex; justify-content: flex-end; gap: 0.6rem; }
.btn:disabled { opacity: 0.6; cursor: not-allowed; }
.btn.ghost { background: transparent; border: 1px solid var(--color-border); color: var(--color-text); }
.btn.ghost:hover:not(:disabled) { border-color: var(--color-accent); }
.btn.sm { font-size: 0.8rem; padding: 0.3rem 0.7rem; }
</style>
