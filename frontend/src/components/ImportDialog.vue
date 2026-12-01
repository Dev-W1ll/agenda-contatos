<script setup lang="ts">
import { ref, watch } from 'vue'
import Dialog from 'primevue/dialog'
import Button from 'primevue/button'
import Message from 'primevue/message'
import Tag from 'primevue/tag'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import { api, ApiError, type ImportReport } from '../api'

const props = defineProps<{ visible: boolean }>()
const emit = defineEmits<{
  (e: 'update:visible', value: boolean): void
  (e: 'imported'): void
}>()

const input = ref<HTMLInputElement | null>(null)
const file = ref<File | null>(null)
const report = ref<ImportReport | null>(null)
const error = ref<string | null>(null)
const busy = ref(false)

watch(
  () => props.visible,
  (open) => {
    if (!open) return
    file.value = null
    report.value = null
    error.value = null
    if (input.value) input.value.value = ''
  }
)

function onPick(event: Event) {
  file.value = (event.target as HTMLInputElement).files?.[0] ?? null
  report.value = null
  error.value = null
}

async function submit() {
  if (!file.value) return
  busy.value = true
  error.value = null
  try {
    report.value = await api.importCsv(file.value)
    if (report.value.imported > 0) emit('imported') // atualiza a lista ao fundo; o diálogo fica aberto com o relatório
  } catch (e) {
    // Arquivo inválido (vazio, cabeçalho errado...) falha inteiro; linhas ruins NÃO caem aqui.
    error.value = e instanceof ApiError ? e.message : 'Falha ao enviar o arquivo.'
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <Dialog
    :visible="visible"
    modal
    header="Importar contatos (CSV)"
    :style="{ width: '40rem' }"
    @update:visible="emit('update:visible', $event)"
  >
    <p class="muted">
      Colunas: <code>nome</code>, <code>email</code>, <code>telefone</code> (separador vírgula ou ponto e vírgula).
      Linhas inválidas são rejeitadas com o motivo; as demais são importadas.
    </p>

    <div class="field">
      <input ref="input" type="file" accept=".csv,text/csv" @change="onPick" />
    </div>

    <Message v-if="error" severity="error" :closable="false" class="summary">{{ error }}</Message>

    <template v-if="report">
      <div class="summary">
        <Tag severity="success" :value="`${report.imported} importado(s)`" />
        <Tag :severity="report.rejected ? 'danger' : 'secondary'" :value="`${report.rejected} rejeitado(s)`" />
        <span class="muted">de {{ report.totalRows }} linha(s) de dados</span>
      </div>

      <DataTable v-if="report.rejections.length" :value="report.rejections" scrollable scroll-height="14rem" size="small">
        <Column field="line" header="Linha" style="width: 5rem" />
        <Column header="Telefone">
          <template #body="{ data }">{{ data.phone || '—' }}</template>
        </Column>
        <Column field="reason" header="Motivo da rejeição" />
      </DataTable>
    </template>

    <div class="footer">
      <Button label="Fechar" severity="secondary" outlined @click="emit('update:visible', false)" />
      <Button label="Importar" icon="pi pi-upload" :disabled="!file" :loading="busy" @click="submit" />
    </div>
  </Dialog>
</template>
