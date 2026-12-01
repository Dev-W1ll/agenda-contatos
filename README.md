# Agenda de Contatos

API REST em **.NET 8** + front em **Vue 3 + PrimeVue**, com regras de negócio de telefone único, importação CSV tolerante a erros, exclusão com restauração em 30 dias e exclusão definitiva por LGPD.

## Recursos

- CRUD de contatos com telefone normalizado e único
- Busca por nome, e-mail ou telefone
- Importação CSV com relatório linha a linha
- Lixeira com restauração durante 30 dias
- Anonimização definitiva para atender fluxos LGPD
- SQLite persistente em Docker
- API documentada com Swagger
- Testes unitários e de integração

## Sumário

- [Como rodar](#como-rodar)
- [API em resumo](#api-em-resumo)
- [Premissas assumidas (e o que perguntar ao produto)](#premissas-assumidas-e-o-que-perguntar-ao-produto)
- [Principais decisões e trade-offs](#principais-decisões-e-trade-offs)
- [O que deixei de fora e por quê](#o-que-deixei-de-fora-e-por-quê)
- [Como usei IA](#como-usei-ia)
- [Tempo gasto](#tempo-gasto)
- [Estrutura do repositório](#estrutura-do-repositório)

---

## Como rodar

### Opção 1 — Docker Compose (recomendado)

Requisitos: Docker + Docker Compose.

```bash
docker compose up --build
```

| Serviço | URL |
|---------|-----|
| Aplicação (front) | http://localhost:5173 |
| API + Swagger | http://localhost:8080/swagger |

O banco SQLite fica no volume `agenda-data` (os dados sobrevivem a `docker compose down`; para zerar use `docker compose down -v`).
Há um CSV de exemplo em `samples/contatos-exemplo.csv` (mistura linhas válidas e inválidas).

Para encerrar os containers:

```bash
docker compose down
```

### Opção 2 — Local (sem Docker)

Requisitos: .NET SDK 8+ e Node 20+.

```bash
# 1) API (porta 5080, definida em launchSettings.json) — cria agenda.db sozinha
cd backend
dotnet run --project src/Agenda.Api

# 2) Front (outro terminal) — o Vite encaminha /api para a porta 5080
cd frontend
npm install
npm run dev          # http://localhost:5173
```

| Serviço | URL |
|---------|-----|
| Aplicação (front) | http://localhost:5173 |
| API + Swagger | http://localhost:5080/swagger |

### Testes

```bash
cd backend
dotnet test
```

Cobrem: normalização e bloqueio de telefone duplicado, importação CSV (válidas/inválidas/duplicadas), exclusão + restauração (29, 30 e 31 dias), anonimização LGPD (inclusive conferindo o banco com SQL cru) e o contrato HTTP (409, 410, import).
O relógio é injetado (`TimeProvider`), então os testes "viajam" 31 dias sem esperar.

---

## API em resumo

| Método | Rota | Descrição | Erros principais |
|--------|------|-----------|------------------|
| GET | `/api/contacts?status=active\|trash&search=` | Lista ativos ou lixeira | — |
| GET | `/api/contacts/{id}` | Detalhe | 404 |
| POST | `/api/contacts` | Cria | 400 `VALIDATION`, **409 `PHONE_DUPLICATE`** |
| PUT | `/api/contacts/{id}` | Atualiza | 400, 404, 409 `PHONE_DUPLICATE`, 409 `CONTACT_TRASHED` |
| DELETE | `/api/contacts/{id}` | Exclusão lógica (lixeira) | 404, 409 `CONTACT_TRASHED` |
| POST | `/api/contacts/{id}/restore` | Restaura (até 30 dias) | 409 `NOT_DELETED`, **410 `RESTORE_WINDOW_EXPIRED`**, 410 `ANONYMIZED` |
| POST | `/api/contacts/{id}/anonymize` | **Exclusão definitiva LGPD (irreversível)**, idempotente | 404 |
| POST | `/api/contacts/import` | Importa CSV (`multipart`, campo `file`) | 400 `CSV_EMPTY` / `CSV_INVALID_HEADER` / `CSV_INVALID_FILE` / `CSV_TOO_LARGE` |

Erros de regra de negócio e de validação do payload retornados pela API seguem o formato `{ "code": "...", "message": "..." }`. Erros de infraestrutura ou de roteamento podem seguir o formato padrão do ASP.NET Core. O front e os testes dependem do **`code`**, nunca do texto.

Resposta da importação (sempre `200`, mesmo com linhas rejeitadas):

```json
{
  "totalRows": 7, "imported": 3, "rejected": 4,
  "rejections": [
    { "line": 4, "phone": "11 91234 5678", "code": "TELEFONE_DUPLICADO_NO_ARQUIVO", "reason": "Telefone repetido no arquivo (já usado na linha 2)." },
    { "line": 5, "phone": "(31) 97777-1111", "code": "NOME_AUSENTE", "reason": "Nome é obrigatório." },
    { "line": 6, "phone": "(41) 96666-2222", "code": "EMAIL_INVALIDO", "reason": "E-mail inválido." },
    { "line": 7, "phone": "12345", "code": "TELEFONE_INVALIDO", "reason": "Telefone inválido: informe DDD + número (10 ou 11 dígitos)." }
  ]
}
```

`line` é a **linha física do arquivo** (o cabeçalho é a linha 1), igual ao número que o editor mostra.

---

## Premissas assumidas (e o que perguntar ao produto)

| # | Ambiguidade | Premissa adotada | Pergunta ao produto |
|---|-------------|------------------|---------------------|
| 1 | **Formato do telefone** | Telefones brasileiros. Guarda só dígitos, com DDD e sem DDI: `+55 (11) 91234-5678` → `11912345678`. Aceita 10 dígitos (fixo) ou 11 (celular, começa com 9). Internacionais são rejeitados. | O sistema terá contatos fora do Brasil? Então guardaríamos E.164 completo. |
| 2 | **Unicidade: só ativos ou toda a base?** | **Toda a base**, incluindo contatos na lixeira. O telefone fica *reservado* durante os 30 dias. | Faz sentido o usuário recadastrar um número que acabou de excluir? (Hoje: ele recebe 409 dizendo que o número está na lixeira.) |
| 3 | **O que acontece após 30 dias** | A restauração é bloqueada **pela regra de negócio** (`410 Gone`), não por um job. O contato expirado é **anonimizado** (por job horário e também "sob demanda" antes de checar duplicidade), o que libera o telefone. | Após 30 dias os dados devem ser apagados mesmo? (Premissa: sim, é o comportamento mais seguro para a LGPD.) |
| 4 | **Anonimização vs. hard delete** | **Anonimização na própria linha**: nome, e-mail e telefone viram `NULL`; permanece um *tombstone* (`Id` aleatório + `CreatedAt`/`DeletedAt`/`AnonymizedAt`). | Existe exigência de manter prova do atendimento ao titular? Se não, trocar por `DELETE` físico é uma linha. |
| 5 | **LGPD em contato ativo** | A exclusão definitiva vale para contato ativo **ou** na lixeira (o titular pode pedir a qualquer momento). Idempotente. | — |
| 6 | **E-mail** | Obrigatório, validado, salvo em minúsculas, **não** é único (só o telefone é). | — |
| 7 | **CSV** | Colunas `nome,email,telefone` em qualquer ordem; separador `,` ou `;` detectado; UTF-8 (com ou sem BOM). Duplicata dentro do próprio arquivo: a **primeira vence**, as demais são rejeitadas. Limite: 5 MB / 10.000 linhas. | A duplicata deve atualizar o contato existente em vez de ser rejeitada? |

---

## Principais decisões e trade-offs

### Arquitetura enxuta
Um único projeto de API com pastas `Domain`, `Data`, `Services`, `Controllers`. **Sem** repositórios, MediatR, AutoMapper ou camadas Clean/Onion.
O `ContactService` usa o `DbContext` direto, porque o EF Core já é a abstração de persistência.
As regras de ciclo de vida (`SoftDelete`, `Restore`, `Anonymize`) ficam **na entidade** `Contact`, então são testáveis sem banco, e a validação (`ContactRules`) é **uma só** para o CRUD e para o CSV.
*Trade-off:* se o domínio crescer (vários agregados, regras entre eles), vale extrair camadas. Hoje seria custo sem benefício.

### Banco: SQLite
- **Por quê:** zero configuração, roda local e no Docker (arquivo num volume) e suporta **índice único**, que é o que realmente garante o telefone único.
- **Contra:** escrita concorrente limitada, sem servidor separado, e `EnsureCreated` no lugar de migrations.
- **Alternativa:** PostgreSQL via Compose. Trocar é `UseNpgsql` + migrations (a tabela e o índice único são os mesmos). Não adotei por não agregar valor ao que está sendo avaliado e por adicionar um container e uma etapa de espera pelo banco.
- **LGPD e SQLite:** o SQLite não sobrescreve páginas apagadas por padrão. Em produção real, usar `PRAGMA secure_delete = ON` (ou Postgres + política de backups). Está descrito como risco, não resolvido aqui.

### Normalização do telefone
Regra em um único lugar (`PhoneNormalizer`), aplicada na entrada de **todos** os caminhos (CRUD e CSV). O DDI `55` só é removido quando o tamanho confirma que ele existe (12/13 dígitos), para não confundir com o DDD 55 (RS).
A unicidade é garantida em duas camadas: checagem no serviço (para devolver uma mensagem boa, inclusive dizendo se o telefone está na lixeira) **e** índice único no banco (para a condição de corrida, que vira 409 também).

### Soft delete × LGPD
São dois mecanismos diferentes e não se misturam:
- **Soft delete** = "lixeira": reversível por 30 dias, dado pessoal preservado.
- **LGPD** = irreversível: apaga o dado pessoal. Depois dela o restore devolve `410 ANONYMIZED`, mesmo dentro dos 30 dias.

`RestorableUntil` é **calculado** (`DeletedAt + 30 dias`), não persistido: a constante `Contact.RestoreWindowDays` é a única fonte da regra. O limite é inclusivo (no instante exato dos 30 dias ainda restaura) e a purga usa o mesmo critério, então as duas regras nunca se contradizem.
O log do evento LGPD registra apenas o `Id` (GUID aleatório, sem relação com a pessoa), nunca nome, e-mail ou telefone.

### Importação CSV
Processa linha a linha: arquivo inválido (vazio, sem o cabeçalho esperado) falha inteiro com 400; **linha ruim vira rejeição com motivo** e o resto entra. As linhas válidas são gravadas em **um único `SaveChanges`** (uma transação).
Parser próprio (~40 linhas) em vez de CsvHelper: trata aspas, `""`, `;` e quebra de linha dentro de campo, e deixa a regra visível numa conversa técnica. *Trade-off:* uma biblioteca madura cobre mais casos extremos.

### Erros previsíveis
`DomainException(status, code, message)` + um `IExceptionFilter` que devolve `{code, message}`. Usei filtro (e não middleware) para que erros esperados não sejam logados como "exceção não tratada".

### Front (Vue 3 + PrimeVue + TypeScript)
Propositalmente pequeno: `App.vue` (lista, busca, lixeira) + 2 componentes de diálogo + `api.ts`. Sem Pinia nem Vue Router, porque são uma tela e três diálogos. O estado vive no `App.vue`.
O front **não reimplementa regra de negócio**: não normaliza telefone nem valida duplicidade, só exibe a mensagem que a API devolve. Isso evita regras duplicadas e divergentes.
O navegador sempre fala com a mesma origem (`/api`): proxy do Vite em dev e nginx em Docker, então não há CORS.

---

## O que deixei de fora e por quê

Recorte consciente para caber em 4–6 h:

| Fora do escopo | Por quê / como seria |
|----------------|----------------------|
| Autenticação/autorização e multi-tenant | Não pedido. Entraria como JWT/OIDC + filtro global por tenant no `DbContext`. |
| Paginação/ordenação no servidor | O front pagina no cliente (15 por página). Para listas grandes: `skip/take` + total na API. |
| Importação assíncrona de CSV grande | O limite é 5 MB/10.000 linhas e roda na requisição. Para mais: upload → fila → job com status consultável. |
| Verificação de duplicidade em massa escalável | O import carrega os telefones existentes em memória. Em milhões de linhas, trocar por staging table + `INSERT … ON CONFLICT`. |
| Migrations do EF | Uso `EnsureCreated` (pragmático para o desafio). Em produção: `dotnet ef migrations`. |
| Job de purga robusto | `BackgroundService` simples. Com várias instâncias seria job único agendado. A regra não depende dele. |
| Trilha de auditoria completa | Só o log do evento LGPD sem dado pessoal e o *tombstone*. Auditoria rica conflita com minimização de dados. |
| Telefones internacionais | Ver premissa 1. |
| Testes de front (Vitest/Playwright) | Priorizei as regras críticas no backend. O front é fino e não tem regra. |
| Observabilidade, rate limit, health check | Fora do recorte. |

---

## Como usei IA

Usei o Claude (Anthropic) para gerar a primeira versão do repositório a partir de um prompt com o enunciado do desafio. A IA gerou o backend **sem compilá-lo** (não havia SDK .NET no ambiente dela), o primeiro `dotnet build` e `dotnet test` reais foram feitos por mim, na minha máquina.

### O que aceitei
- **Plano e premissas antes do código:** arquitetura enxuta (um projeto de API, sem repositórios/MediatR) e premissas de negócio (telefone reservado na lixeira por 30 dias, anonimização em vez de hard delete, CSV tolerante a linhas ruins), conferidas contra o enunciado e documentadas neste README.
- **Índice único no banco** como garantia final do telefone, com a checagem no serviço só para a mensagem amigável.
- **`TimeProvider` injetado** para testar a janela de 30 dias (29, 30 e 31 dias) sem esperar.
- **Regras de ciclo de vida na entidade `Contact`** e validação única (`ContactRules`) para CRUD e CSV.
- **Front fino**, sem Pinia/Router, que só exibe a mensagem que a API devolve.
- **Sugestões da revisão assistida por IA:** corrigir as quatro inconsistências encontradas: anonimizar contatos expirados também no acesso por ID, padronizar erros de model binding, evitar resultados de busca fora de ordem e atualizar o exemplo de rejeições CSV.

### O que corrigi
- **502 no Docker Compose:** o `appsettings.json` fixava `"Urls": "http://localhost:5080"`, que sobrescrevia o `ASPNETCORE_URLS=http://+:8080` do container. A API escutava na porta errada e o nginx não alcançava `api:8080`. Diagnostiquei com `docker compose logs api`; removi `Urls` do `appsettings.json` e movi a porta 5080 para `Properties/launchSettings.json`, que só vale no `dotnet run` local.
- **Contexto das rejeições do CSV:** acrescentei o telefone original de cada linha rejeitada à resposta da API e à tabela do front, junto da linha e do motivo. O motivo/código da rejeição continua igual; agora o usuário também consegue identificar o número informado. Cobri o campo nos testes de importação e no contrato HTTP.
- **Expiração no detalhe:** o GET por ID agora anonimiza um contato expirado antes de responder `404`, sem depender da próxima execução da purga horária.
- **Erros de entrada:** configurei a resposta automática de model binding para usar `400` com `{ "code": "VALIDATION", "message": "..." }`, e acrescentei teste para JSON malformado. O README também esclarece que erros de infraestrutura/roteamento podem manter o formato padrão do ASP.NET Core.
- **Busca concorrente:** a tela só aplica resultado, erro e estado de carregamento da requisição mais recente, evitando que uma busca antiga sobrescreva a atual.
- **Exemplo da API:** atualizei o relatório de importação para incluir `phone` e as quatro linhas rejeitadas do CSV de exemplo.

### O que rejeitei
Escolhas de recorte, justificadas em "Principais decisões e trade-offs":
- PostgreSQL no Compose (SQLite basta e tem índice único).
- MediatR/CQRS/camadas Clean (custo sem benefício para um único agregado).
- CsvHelper (parser próprio de ~40 linhas, mais fácil de explicar e alterar ao vivo).
- libphonenumber (a premissa é número brasileiro).
- Pinia/Vue Router no front.
- Autenticação/autorização nesta etapa: permanece fora do escopo do desafio e é requisito antes de expor a API com dados reais.
- Divisão do bundle do front: deixada como otimização futura; o aviso de tamanho não impede o build nem o funcionamento.

---

## Tempo gasto

Tempos aproximados, não cronometrados.

| Etapa | Estimado | Real (aprox.) |
| ----- | -------- | ------------- |
| Setup (backend, front, solution) | 0h20 | 0h15 |
| Domínio: telefone, soft delete, LGPD | 1h00 | 0h30 |
| Importação CSV | 0h45 | 0h25 |
| Testes (unitários + integração) | 0h50 | 0h35 |
| Front-end (lista, formulário, lixeira, import) | 1h15 | 0h45 |
| Docker + README | 0h40 | 0h45 |
| Ambiente, depuração e ajustes pós-IA | — | 1h15 |
| Revisão final, correções, validação e commits | 0h20 | 1h00 |
| **Total** | **5h10** | **5h30** |

---

## Estrutura do repositório

```
agenda-contatos/
├── backend/
│   ├── Agenda.sln
│   ├── Dockerfile
│   ├── src/Agenda.Api/
│   │   ├── Domain/        Contact, PhoneNormalizer, ContactRules, DomainException
│   │   ├── Data/          AgendaDbContext (índice único em Telefone)
│   │   ├── Services/      ContactService, CsvParser, CsvImportService, PurgeBackgroundService, Dtos
│   │   ├── Controllers/   ContactsController, DomainExceptionFilter
│   │   ├── Properties/    launchSettings.json (porta 5080 no dotnet run local)
│   │   ├── appsettings.json
│   │   └── Program.cs
│   └── tests/Agenda.Tests/   xUnit: unitários + integração (WebApplicationFactory)
├── frontend/              Vue 3 + PrimeVue + TS (App.vue, components/, api.ts), Dockerfile, nginx.conf
├── samples/contatos-exemplo.csv
└── docker-compose.yml
```
