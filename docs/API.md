# Referência da API de Chamados

Esta página descreve todas as rotas, com campos, exemplos e erros. Para instalar e rodar o projeto, veja o [README](../README.md). Para entender como a API funciona por dentro, veja a [arquitetura](ARQUITETURA.md).

Com a API rodando localmente:

- **Endereço base:** `http://localhost:8080`
- **Swagger, para testar as rotas:** <http://localhost:8080/swagger>
- **OpenAPI, para importar em ferramentas como Postman ou Insomnia:** <http://localhost:8080/openapi/v1.json>

## Conteúdo

- [Convenções](#convenções)
- [Como usar o JWT de 15 minutos](#como-usar-o-jwt-de-15-minutos)
- [Erros](#erros)
- [Autenticação](#autenticação)
- [Usuários](#usuários)
- [Saúde da API](#saúde-da-api)

## Convenções

- Envie e receba JSON. Nas requisições com corpo, use `Content-Type: application/json`.
- As datas vêm em UTC, no formato ISO 8601, como `2026-11-30T00:51:26.974205Z`.
- Nos exemplos, ids, datas e códigos são ilustrativos.
- Campos de texto obrigatórios não podem ficar em branco nem ter só espaços.
- O campo `perfil` aceita `Solicitante`, `Tecnico` e `Gestor`, sem acento.

### Paginação

`GET /usuarios` é paginada e aceita estes parâmetros:

| Parâmetro | Padrão | Limite |
| --- | --- | --- |
| `pagina` | 1 | De 1 a 1.000.000 |
| `tamanho` | 20 | De 1 a 100 |

A resposta tem `itens`, `pagina`, `tamanho`, `total` e `totalPaginas`.

## Como usar o JWT de 15 minutos

1. Faça login em [`POST /auth/login`](#post-authlogin) e guarde o `token` (JWT) e o `refreshToken`.
2. Envie o JWT em todas as rotas protegidas:

   ```http
   Authorization: Bearer <token>
   ```

3. Quando o JWT expirar, a API responde 401 com `"codigo": "token_expirado"`. Envie o refresh token para [`POST /auth/refresh`](#post-authrefresh) e repita a requisição com o novo JWT.
4. Se o código for `sessao_encerrada` ou a renovação responder 401, peça o login de novo.

A cada requisição com JWT, a API confere se a sessão está no prazo e consulta no banco se o usuário está ativo. Ela também usa o perfil atual do usuário, mesmo que o JWT tenha sido emitido com outro. Por isso, desativação e troca de perfil valem já na próxima requisição.

O logout não cancela os tokens: o cliente precisa apagá-los. Quem tiver uma cópia do refresh token pode renovar o acesso até a sessão terminar.

Para evitar o erro `token_expirado`, renove o JWT 30 segundos antes de ele expirar, como o Swagger deste projeto faz.

Exemplo em JavaScript:

```js
const base = 'http://localhost:8080';
let sessao;

async function enviar(rota, corpo) {
  const resposta = await fetch(base + rota, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(corpo),
  });
  if (!resposta.ok) throw new Error((await resposta.json()).detail ?? `Erro ${resposta.status}`);
  return resposta.json();
}

function guardar(dados) {
  sessao = { ...dados, venceEm: Date.now() + dados.expiraEmSegundos * 1000 };
}

export async function entrar(email, senha) {
  guardar(await enviar('/auth/login', { email, senha }));
}

export async function chamar(rota, opcoes = {}) {
  // Renova o JWT 30 segundos antes de ele expirar.
  if (Date.now() > sessao.venceEm - 30000) {
    guardar(await enviar('/auth/refresh', { refreshToken: sessao.refreshToken }));
  }
  return fetch(base + rota, {
    ...opcoes,
    headers: { ...opcoes.headers, Authorization: `Bearer ${sessao.token}` },
  });
}
```

### Conteúdo do JWT

| Claim | Conteúdo |
| --- | --- |
| `sub` | Id do usuário |
| `name` | Nome |
| `email` | E-mail |
| `perfil` | Perfil no momento da emissão. As permissões seguem o perfil atual, que está no banco |
| `sessao_exp` | Fim da sessão. Depois dessa data, o JWT não é aceito, mesmo que ainda esteja no prazo |
| `jti` | Id único do token |
| `iat`, `nbf` | Data de emissão e início da validade |
| `exp` | Data de expiração: 15 minutos após a emissão |
| `iss`, `aud` | Emissor e público: `chamados-api` |

O refresh token também é um JWT, mas tem outro `aud` (`chamados-api:refresh`) e não traz nome, e-mail, perfil nem `sessao_exp`. Ele expira no fim da sessão. Um tipo de token não pode ser usado no lugar do outro.

O conteúdo dos tokens é assinado, mas não criptografado. Quem tiver um token consegue ler esses dados.

## Erros

Os erros usam o formato Problem Details, com `Content-Type: application/problem+json`:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.10",
  "title": "Conflito",
  "status": 409,
  "detail": "Este e-mail já está cadastrado.",
  "traceId": "00-77e1e130c5f9852de803c7f4366dfd2b-e9d8ad6e9bfc7a64-00"
}
```

| Campo | Significado |
| --- | --- |
| `type` | Link para a definição do status HTTP |
| `title` | Nome do erro |
| `status` | Status HTTP |
| `detail` | Explicação do erro. Nem todos os erros têm, como o 403 por falta de permissão do perfil |
| `traceId` | Código para encontrar a requisição nos logs |
| `errors` | Só em erros de validação (400): problemas de cada campo |
| `codigo` | Só em erros do JWT (401): `token_expirado`, `sessao_encerrada` ou `token_invalido` |

| Status | Quando acontece | O que fazer |
| --- | --- | --- |
| 400 | Dados inválidos ou JSON malformado | Corrija os campos indicados em `errors`. Se o JSON não puder ser lido, algumas mensagens vêm em inglês |
| 401 | Login, sessão ou JWT inválido | Veja a tabela abaixo |
| 403 | O perfil não permite a ação | Use uma conta com o perfil necessário |
| 404 | O usuário ou a rota não existe. Sem um JWT válido, uma rota que não existe responde 401 | Confira o id e o endereço |
| 405 | A rota não aceita esse método HTTP | Confira o método |
| 409 | O e-mail já foi cadastrado | Use outro e-mail |
| 415 | O corpo não foi enviado como JSON | Use `Content-Type: application/json` |
| 422 | Uma regra de negócio impede a ação | Leia o `detail` |
| 500 | Erro inesperado | Informe o `traceId` ao suporte |

| Erro 401 | Significado | O que fazer |
| --- | --- | --- |
| `codigo`: `token_expirado` | O JWT passou dos 15 minutos | Use `POST /auth/refresh` |
| `codigo`: `sessao_encerrada` | A sessão terminou ou o usuário foi desativado | Use `POST /auth/login`. Se o login falhar, fale com o gestor |
| `codigo`: `token_invalido` | O JWT não foi enviado ou não é válido | Use `POST /auth/login` |
| Sem `codigo`, em `/auth/login` | E-mail ou senha incorretos, ou usuário desativado | Confira os dados ou fale com o gestor |
| Sem `codigo`, em `/auth/refresh` | O refresh token é inválido ou venceu, ou o usuário foi desativado | Faça login de novo |

Exemplo de erro de validação:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "Dados inválidos",
  "status": 400,
  "errors": {
    "Nome": ["O campo Nome é obrigatório."],
    "Email": ["Informe um e-mail válido."],
    "Senha": ["A senha deve ter entre 8 e 128 caracteres."]
  },
  "traceId": "00-dfa71d480601e03d297d1da4b98f69ba-d783f003058a3b23-00"
}
```

Nas seções a seguir, a lista de erros não repete o 401 das rotas protegidas nem os erros 405, 415 e 500.

---

## Autenticação

Estas rotas não exigem JWT.

### `POST /auth/register`

Cadastra um usuário. Todo cadastro começa com o perfil `Solicitante`, e só o gestor pode mudá-lo.

| Campo | Obrigatório | Regra |
| --- | --- | --- |
| `nome` | Sim | Até 120 caracteres |
| `email` | Sim | E-mail válido e único, com até 200 caracteres. Maiúsculas e minúsculas não fazem diferença |
| `senha` | Sim | De 8 a 128 caracteres |

```json
{
  "nome": "Ana Souza",
  "email": "ana@example.com",
  "senha": "senha-exemplo-123"
}
```

**Resposta 201:**

```json
{
  "id": 2,
  "nome": "Ana Souza",
  "email": "ana@example.com",
  "perfil": "Solicitante",
  "ativo": true
}
```

**Erros:** 400 e 409 (e-mail já cadastrado).

### `POST /auth/login`

Retorna o JWT e o refresh token. Cada login gera novos tokens, então o usuário pode usar vários dispositivos ao mesmo tempo.

| Campo | Obrigatório | Regra |
| --- | --- | --- |
| `email` | Sim | Até 200 caracteres |
| `senha` | Sim | Até 128 caracteres |

```json
{
  "email": "ana@example.com",
  "senha": "senha-exemplo-123"
}
```

**Resposta 200:**

```json
{
  "token": "<JWT>",
  "tipo": "Bearer",
  "expiraEmSegundos": 900,
  "refreshToken": "<refresh token>",
  "sessaoExpiraEm": "2026-11-30T08:51:26.3948594Z"
}
```

| Campo | Significado |
| --- | --- |
| `token` | JWT para usar nas rotas protegidas |
| `tipo` | Sempre `Bearer` |
| `expiraEmSegundos` | Validade do JWT em segundos: sempre 900 (15 minutos) |
| `refreshToken` | Serve só para renovar o JWT e sair. Guarde-o com o mesmo cuidado que uma senha |
| `sessaoExpiraEm` | Quando será preciso fazer login de novo. O padrão é 8 horas depois do login |

**Erros:** 400 e 401. A mensagem do 401 é a mesma para e-mail inexistente, senha errada e usuário desativado, para não revelar quais e-mails estão cadastrados.

### `POST /auth/refresh`

Emite um novo JWT de 15 minutos com os dados atuais do usuário, inclusive o perfil. A renovação não prolonga a sessão nem muda o refresh token.

| Campo | Obrigatório | Regra |
| --- | --- | --- |
| `refreshToken` | Sim | Até 2.048 caracteres |

```json
{
  "refreshToken": "<refresh token>"
}
```

**Resposta 200:** os mesmos campos de `POST /auth/login`, com um novo `token`.

**Erros:** 400 e 401 (refresh token inválido ou vencido, ou usuário desativado).

### `POST /auth/logout`

Indica que o usuário saiu. **A API não cancela os tokens.** O cliente precisa apagar o JWT e o refresh token, que valem até vencer.

O corpo é o mesmo de `POST /auth/refresh`.

**Resposta 204:** sem corpo. A resposta é a mesma se o refresh token for inválido.

**Erro:** 400.

---

## Usuários

**Acesso:** só o gestor.

### `GET /usuarios`

Lista os usuários em ordem de nome. Aceita [paginação](#paginação) e estes filtros:

| Parâmetro | Função |
| --- | --- |
| `perfil` | Mostra só usuários com este perfil |
| `ativo` | `true` mostra só os ativos e `false`, só os desativados |

Exemplo: `GET /usuarios?perfil=Tecnico`

**Resposta 200:**

```json
{
  "itens": [
    {
      "id": 3,
      "nome": "Bruno Lima",
      "email": "bruno@example.com",
      "perfil": "Tecnico",
      "ativo": true
    }
  ],
  "pagina": 1,
  "tamanho": 20,
  "total": 1,
  "totalPaginas": 1
}
```

**Erros:** 400 e 403.

### `PATCH /usuarios/{id}`

Muda o perfil, ativa ou desativa um usuário. Envie ao menos um campo; os omitidos não mudam.

| Campo | Obrigatório | Regra |
| --- | --- | --- |
| `perfil` | Não | `Solicitante`, `Tecnico` ou `Gestor` |
| `ativo` | Não | `false` desativa e `true` reativa |

```json
{
  "perfil": "Tecnico"
}
```

A mudança vale já na próxima requisição do usuário. Um usuário desativado perde o acesso. Se for reativado, os tokens dele que ainda estiverem no prazo voltam a valer.

**Resposta 200:** o usuário atualizado, com os mesmos campos da lista.

**Erros:** 400, 403, 404 e 422 (o gestor não pode alterar a própria conta).

---

## Saúde da API

Estas rotas não exigem JWT, respondem em texto e não aparecem no Swagger.

| Rota | O que verifica | Quando usar |
| --- | --- | --- |
| `GET /health` | Se a API está no ar, sem consultar o banco | Verificações frequentes, como as do Render |
| `GET /health/ready` | Se a API consegue se conectar ao banco | Diagnóstico de problemas |

As duas respondem 200 e `Healthy` quando está tudo certo. Se não houver conexão com o banco, `/health/ready` responde 503 e `Unhealthy`. Isso pode levar mais de um minuto, porque a API tenta se conectar várias vezes antes de desistir.

`/health` não consulta o banco de propósito: verificações frequentes impediriam o Neon de suspender o banco quando ele não está em uso.
