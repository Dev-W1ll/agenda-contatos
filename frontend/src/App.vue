<script setup lang="ts">
import { onMounted, ref, watch } from 'vue'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import Button from 'primevue/button'
import InputText from 'primevue/inputtext'
import SelectButton from 'primevue/selectbutton'
import Toast from 'primevue/toast'
import ConfirmDialog from 'primevue/confirmdialog'
import { useToast } from 'primevue/usetoast'
import { useConfirm } from 'primevue/useconfirm'
import ContactFormDialog from './components/ContactFormDialog.vue'
import ImportDialog from './components/ImportDialog.vue'
import { api, ApiError, formatDate, formatPhone, type Contact } from './api'

const toast = useToast()
const confirm = useConfirm()

const mode = ref<'active' | 'trash'>('active')
const modes = [
  { label: 'Ativos', value: 'active' },
  { label: 'Lixeira (30 dias)', value: 'trash' }
]
const search = ref('')
const contacts = ref<Contact[]>([])
const loading = ref(false)

const formVisible = ref(false)
const editing = ref<Contact | null>(null)
const importVisible = ref(false)
let latestLoad = 0

function fail(e: unknown) {
  const detail = e instanceof ApiError ? e.message : 'Falha ao comunicar com a API.'
  toast.add({ severity: 'error', summary: 'Erro', detail, life: 5000 })
}

async function load() {
  const requestId = ++latestLoad
  loading.value = true
  try {
    const result = await api.list(search.value, mode.value === 'trash')
    if (requestId === latestLoad) contacts.value = result
  } catch (e) {
    if (requestId === latestLoad) fail(e)
  } finally {
    if (requestId === latestLoad) loading.value = false
  }
}

let debounce: ReturnType<typeof setTimeout>
watch(search, () => {
  clearTimeout(debounce)
  debounce = setTimeout(load, 300)
})
watch(mode, load)
onMounted(load)

async function run(action: () => Promise<unknown>, success: string) {
  try {
    await action()
    toast.add({ severity: 'success', summary: success, life: 3000 })
    await load()
  } catch (e) {
    fail(e)
  }
}

function openNew() {
  editing.value = null
  formVisible.value = true
}

function openEdit(contact: Contact) {
  editing.value = contact
  formVisible.value = true
}

function askDelete(contact: Contact) {
  confirm.require({
    header: 'Excluir contato',
    message: `Mover "${contact.nome}" para a lixeira? Você poderá restaurá-lo por 30 dias.`,
    icon: 'pi pi-trash',
    rejectProps: { label: 'Cancelar', severity: 'secondary', outlined: true },
    acceptProps: { label: 'Excluir', severity: 'danger' },
    accept: () => run(() => api.remove(contact.id), 'Contato movido para a lixeira')
  })
}

function askAnonymize(contact: Contact) {
  confirm.require({
    header: 'Exclusão definitiva (LGPD)',
    message: `Apagar DEFINITIVAMENTE os dados pessoais de "${contact.nome}"? Esta ação é irreversível e não pode ser restaurada.`,
    icon: 'pi pi-exclamation-triangle',
    rejectProps: { label: 'Cancelar', severity: 'secondary', outlined: true },
    acceptProps: { label: 'Apagar definitivamente', severity: 'danger' },
    accept: () => run(() => api.anonymize(contact.id), 'Dados pessoais removidos (LGPD)')
  })
}
</script>

<template>
  <Toast />
  <ConfirmDialog />

  <main class="page">
    <header class="top">
      <h1>Agenda de Contatos</h1>
      <div class="actions">
        <Button label="Importar CSV" icon="pi pi-upload" severity="secondary" outlined @click="importVisible = true" />
        <Button label="Novo contato" icon="pi pi-plus" @click="openNew" />
      </div>
    </header>

    <div class="filters">
      <SelectButton v-model="mode" :options="modes" option-label="label" option-value="value" :allow-empty="false" />
      <InputText v-model="search" class="search" placeholder="Buscar por nome, e-mail ou telefone" />
    </div>

    <DataTable :value="contacts" :loading="loading" data-key="id" striped-rows paginator :rows="15">
      <template #empty>
        {{ mode === 'trash' ? 'A lixeira está vazia.' : 'Nenhum contato encontrado.' }}
      </template>

      <Column field="nome" header="Nome" />
      <Column field="email" header="E-mail" />
      <Column header="Telefone">
        <template #body="{ data }">{{ formatPhone(data.telefone) }}</template>
      </Column>
      <Column v-if="mode === 'trash'" header="Restaurável até">
        <template #body="{ data }">{{ formatDate(data.restorableUntil) }}</template>
      </Column>

      <Column header="" style="width: 11rem">
        <template #body="{ data }">
          <div class="row-actions">
            <template v-if="mode === 'active'">
              <Button icon="pi pi-pencil" text rounded aria-label="Editar" @click="openEdit(data)" />
              <Button icon="pi pi-trash" text rounded severity="warn" aria-label="Mover para a lixeira" @click="askDelete(data)" />
            </template>
            <Button
              v-else
              icon="pi pi-replay"
              text
              rounded
              aria-label="Restaurar"
              @click="run(() => api.restore(data.id), 'Contato restaurado')"
            />
            <Button
              icon="pi pi-shield"
              text
              rounded
              severity="danger"
              aria-label="Exclusão definitiva (LGPD)"
              @click="askAnonymize(data)"
            />
          </div>
        </template>
      </Column>
    </DataTable>
  </main>

  <ContactFormDialog v-model:visible="formVisible" :contact="editing" @saved="run(async () => {}, 'Contato salvo')" />
  <ImportDialog v-model:visible="importVisible" @imported="load" />
</template>
