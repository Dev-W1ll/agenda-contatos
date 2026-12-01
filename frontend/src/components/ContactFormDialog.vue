<script setup lang="ts">
import { ref, watch } from 'vue'
import Dialog from 'primevue/dialog'
import InputText from 'primevue/inputtext'
import Button from 'primevue/button'
import Message from 'primevue/message'
import { api, ApiError, formatPhone, type Contact } from '../api'

const props = defineProps<{ visible: boolean; contact: Contact | null }>()
const emit = defineEmits<{
  (e: 'update:visible', value: boolean): void
  (e: 'saved'): void
}>()

const form = ref({ nome: '', email: '', telefone: '' })
const error = ref<string | null>(null)
const saving = ref(false)

// Reinicia o formulário toda vez que o diálogo abre (novo ou edição).
watch(
  () => props.visible,
  (open) => {
    if (!open) return
    form.value = {
      nome: props.contact?.nome ?? '',
      email: props.contact?.email ?? '',
      telefone: formatPhone(props.contact?.telefone ?? null)
    }
    error.value = null
  }
)

async function save() {
  saving.value = true
  error.value = null
  try {
    if (props.contact) await api.update(props.contact.id, form.value)
    else await api.create(form.value)
    emit('update:visible', false)
    emit('saved')
  } catch (e) {
    // 400 (validação) e 409 (telefone duplicado) chegam com mensagem pronta da API.
    error.value = e instanceof ApiError ? e.message : 'Falha ao comunicar com a API.'
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <Dialog
    :visible="visible"
    modal
    :header="contact ? 'Editar contato' : 'Novo contato'"
    :style="{ width: '28rem' }"
    @update:visible="emit('update:visible', $event)"
  >
    <form class="form" @submit.prevent="save">
      <Message v-if="error" severity="error" :closable="false">{{ error }}</Message>

      <div class="field">
        <label for="nome">Nome</label>
        <InputText id="nome" v-model="form.nome" autofocus />
      </div>
      <div class="field">
        <label for="email">E-mail</label>
        <InputText id="email" v-model="form.email" type="email" />
      </div>
      <div class="field">
        <label for="telefone">Telefone</label>
        <InputText id="telefone" v-model="form.telefone" placeholder="(11) 91234-5678" />
        <small>Qualquer formatação é aceita; o sistema compara apenas os dígitos.</small>
      </div>

      <div class="footer">
        <Button type="button" label="Cancelar" severity="secondary" outlined @click="emit('update:visible', false)" />
        <Button type="submit" label="Salvar" icon="pi pi-check" :loading="saving" />
      </div>
    </form>
  </Dialog>
</template>
