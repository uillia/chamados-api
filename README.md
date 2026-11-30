# API de Chamados

Base da API de chamados, com autenticação e gerenciamento de usuários. Há três perfis de acesso: solicitante, técnico e gestor.

**Tecnologias:** ASP.NET Core 10 (LTS), Entity Framework Core, PostgreSQL (Neon em produção), xUnit, Docker, Render e GitHub Actions.

## Documentação

| Documento | Conteúdo |
| --- | --- |
| Este README | Como rodar, configurar, testar e publicar |
| [Referência da API](docs/API.md) | Rotas, campos, exemplos e erros |
| [Arquitetura](docs/ARQUITETURA.md) | Estrutura, login, banco, logs, testes e limites atuais |
| [Swagger](http://localhost:8080/swagger) | Página para testar as rotas, com a API rodando |

## Como rodar

É preciso ter o Docker e um banco PostgreSQL que já tenha as [tabela que a API espera](docs/ARQUITETURA.md#banco-de-dados). **A API não cria tabelas nem o [primeiro gestor](#criar-o-primeiro-gestor).** O SDK do .NET não precisa estar instalado.

1. Copie `.env.example` para `.env`.
2. Preencha `JWT_CHAVE` e os dados do banco (`PGHOST`, `PGDATABASE`, `PGUSER` e `PGPASSWORD`). Para gerar a chave, use `openssl rand -hex 32`.
3. Suba a API:

   ```bash
   docker compose up --build -d
   ```

4. Abra <http://localhost:8080/swagger>.
5. Execute `POST /auth/login` com um usuário cadastrado.

No Swagger, o JWT é enviado e renovado automaticamente depois do login.

Para parar, use `docker compose down`. Isso não afeta o banco.

### Criar o primeiro gestor

1. Cadastre a pessoa em `POST /auth/register`.
2. No banco, mude o perfil dela, trocando o e-mail abaixo:

   ```sql
   UPDATE usuarios SET perfil = 'ADMIN' WHERE lower(email) = lower('gestor@example.com');
   ```

No banco, o gestor se chama `ADMIN`. Na API, o perfil dele é `Gestor`. Depois, ele pode mudar o perfil dos outros usuários pela API.

## Configuração

### Variáveis do `.env`

O Docker Compose lê estas variáveis do `.env`. Depois de mudar alguma, repita o comando `up` que você usa. O comando `docker compose restart` não aplica as mudanças.

| Variável | Descrição |
| --- | --- |
| `JWT_CHAVE` | **Obrigatória.** Chave que assina o JWT, com pelo menos 32 caracteres. Se mudar, todos os tokens deixam de valer, e os usuários precisam fazer login de novo |
| `API_PORTA` | Porta da API nesta máquina. O padrão é 8080 |
| `PGHOST`, `PGDATABASE`, `PGUSER` e `PGPASSWORD` | **Obrigatórias.** Dados da conexão com o banco |
| `PGSSLMODE` | Segurança da conexão. O padrão é `require`, que exige criptografia |

O `.env` tem senhas e está no `.gitignore`. **Nunca o envie para o Git.**

### Configurações da API

A API usa os nomes abaixo. O Docker Compose preenche alguns deles com valores do `.env`: `JWT_CHAVE`, por exemplo, vira `Jwt__Chave`. Para mudar os que não estão no `.env`, adicione-os em `environment`, no arquivo do Docker Compose, ou nas variáveis do Render. **Só colocá-los no `.env` não tem efeito.**

| Configuração | Padrão | Descrição |
| --- | --- | --- |
| `ConnectionStrings__Padrao` | — | Conexão com o banco, no formato `Host=...;Database=...` ou `postgresql://...`. Se definida, a API ignora as variáveis `PG*` |
| `PGPORT` | 5432 | Porta do banco, usada com as variáveis `PG*` |
| `Jwt__Chave` | — | O mesmo que `JWT_CHAVE` |
| `Jwt__SessaoHoras` | 8 | Duração da sessão, de 1 a 720 horas |
| `Jwt__Emissor` e `Jwt__Audiencia` | `chamados-api` | Emissor e público do JWT |
| `PORT` | — | Porta em que a API roda. É definida pelo Render. No Docker, sem ela, a API usa a 8080 |

A validade do JWT, de 15 minutos, é fixa em [JwtOpcoes.cs](src/Chamados.Api/Autenticacao/JwtOpcoes.cs). Se você mudá-la, atualize também os testes e os textos que citam esse prazo.

## Autenticação

1. O login retorna um **JWT**, que vale 15 minutos, e um **refresh token**.
2. O JWT é enviado em todas as rotas protegidas.
3. Antes de o JWT expirar, use o refresh token em `POST /auth/refresh` para receber outro. Isso pode ser feito até a sessão terminar, 8 horas depois do login.

A cada requisição com JWT, a API confere no banco a situação e o perfil do usuário. Por isso, **desativação e troca de perfil valem já na próxima requisição**.

Os tokens não ficam no banco. **O logout não cancela os tokens: o cliente precisa apagá-los.** Quem tiver uma cópia do refresh token pode renovar o acesso até a sessão terminar.

Veja como [usar o JWT](docs/API.md#como-usar-o-jwt-de-15-minutos), com um exemplo em JavaScript, e [como as sessões funcionam](docs/ARQUITETURA.md#autenticação-e-sessões).

## Rotas

A [referência da API](docs/API.md) detalha todas as rotas, com campos, exemplos e erros. No Swagger, dá para testar as rotas de autenticação e usuários.

| Método e rota | Função | Quem pode usar |
| --- | --- | --- |
| `POST /auth/register` | Cadastrar solicitante | Público |
| `POST /auth/login` | Entrar | Público |
| `POST /auth/refresh` | Renovar o JWT | Quem tem refresh token |
| `POST /auth/logout` | Sair | Quem tem refresh token |
| `GET /usuarios` | Listar usuários, com filtros e paginação | Gestor |
| `PATCH /usuarios/{id}` | Alterar perfil ou situação | Gestor, exceto na própria conta |
| `GET /health` | Verificar se a API está no ar | Público |
| `GET /health/ready` | Verificar a API e a conexão com o banco | Público |

Solicitantes e técnicos conseguem entrar, mas ainda não há outras rotas para esses perfis.

### Erros

Os erros seguem o formato Problem Details (`application/problem+json`):

| Status | Significado |
| --- | --- |
| 400 | Dados inválidos |
| 401 | Login ou refresh token inválido, sessão encerrada, usuário desativado ou JWT ausente, inválido ou expirado |
| 403 | O perfil não permite a ação |
| 404 | O usuário ou a rota não existe |
| 409 | E-mail já cadastrado |
| 422 | Regra de negócio violada |
| 500 | Erro inesperado |

Veja [todos os erros e o que fazer em cada caso](docs/API.md#erros).

## Testes

```bash
docker compose -f docker-compose.testes.yml run --rm testes
docker compose -f docker-compose.testes.yml down
```

O primeiro comando roda os testes, e o segundo remove os contêineres usados por eles. Os testes de integração usam a API completa e um PostgreSQL temporário, separado do banco da API. Veja [o que cada arquivo testa](docs/ARQUITETURA.md#testes).

## Publicar no Render

O `render.yaml` define o serviço, e o workflow `.github/workflows/ci.yml` roda os testes e gera a imagem Docker a cada push na `main` e em cada pull request.

1. Envie o projeto para um repositório no GitHub.
2. No Render, crie um **Blueprint** a partir desse repositório.
3. Preencha as variáveis pedidas: os dados do banco. O Render gera a chave do JWT.

O Render usa `/health` para saber se a API está no ar. Depois da configuração inicial, cada push na `main` só é publicado se as verificações do GitHub Actions passarem.
