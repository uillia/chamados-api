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

Só é preciso ter o Docker. O SDK do .NET não precisa estar instalado.

1. Copie `.env.example` para `.env`.
2. Preencha `JWT_CHAVE`, `GESTOR_SENHA` e `POSTGRES_PASSWORD`. Para gerar valores seguros, use `openssl rand -hex 32`.
3. Suba a API e o banco local:

   ```bash
   docker compose up --build -d
   ```

4. Abra <http://localhost:8080/swagger>.
5. Execute `POST /auth/login` com o `GESTOR_EMAIL` e a `GESTOR_SENHA` do `.env`.

No Swagger, o JWT é enviado e renovado automaticamente depois do login.

O primeiro gestor é criado quando a API inicia e ainda não há nenhum gestor no banco. Mudar `GESTOR_SENHA` depois disso não altera a senha dele.

Para parar, use `docker compose down`. Os dados são mantidos. **`docker compose down -v` apaga o banco local.**

## Configuração

### Variáveis do `.env`

O Docker Compose lê estas variáveis do `.env`. Depois de mudar alguma, repita o comando `up` que você usa. O comando `docker compose restart` não aplica as mudanças.

| Variável | Usada em | Descrição |
| --- | --- | --- |
| `JWT_CHAVE` | Local e Neon | **Obrigatória.** Chave que assina o JWT, com pelo menos 32 caracteres. Se mudar, os JWTs já emitidos deixam de valer, mas podem ser renovados enquanto a sessão existir |
| `GESTOR_EMAIL` e `GESTOR_SENHA` | Local e Neon | **Obrigatórias.** Dados do primeiro gestor |
| `GESTOR_NOME` | Local e Neon | Nome do primeiro gestor. O padrão é `Gestor` |
| `API_PORTA` | Local e Neon | Porta da API nesta máquina. O padrão é 8080 |
| `POSTGRES_PASSWORD` | Local | **Obrigatória.** Senha do banco local. Só define a senha quando o banco é criado. Se mudar depois, a API não consegue mais se conectar |
| `PGHOST`, `PGDATABASE`, `PGUSER` e `PGPASSWORD` | Neon | **Obrigatórias no Neon.** Dados da conexão |
| `PGSSLMODE` | Neon | Segurança da conexão. O padrão é `require`, que exige criptografia |
| `APLICAR_MIGRATIONS` | Neon | O padrão é `false`. No ambiente local, as migrations são sempre aplicadas |

O `.env` tem senhas e está no `.gitignore`. **Nunca o envie para o Git.**

### Configurações da API

A API usa os nomes abaixo. O Docker Compose preenche alguns deles com valores do `.env`: `JWT_CHAVE`, por exemplo, vira `Jwt__Chave`. Para mudar os que não estão no `.env`, adicione-os em `environment`, no arquivo do Docker Compose, ou nas variáveis do Render. **Só colocá-los no `.env` não tem efeito.**

| Configuração | Padrão | Descrição |
| --- | --- | --- |
| `ConnectionStrings__Padrao` | — | Conexão com o banco, no formato `Host=...;Database=...` ou `postgresql://...`. Se definida, a API ignora as variáveis `PG*` |
| `PGPORT` | 5432 | Porta do banco, usada com as variáveis `PG*` |
| `Banco__AplicarMigrations` | `true` | Aplica as migrations pendentes ao iniciar |
| `Jwt__Chave` | — | O mesmo que `JWT_CHAVE` |
| `Jwt__SessaoHoras` | 8 | Duração da sessão, de 1 a 720 horas |
| `Jwt__Emissor` e `Jwt__Audiencia` | `chamados-api` | Emissor e público do JWT |
| `Gestor__Nome`, `Gestor__Email` e `Gestor__Senha` | Nome: `Gestor` | Dados do primeiro gestor |
| `PORT` | — | Porta em que a API roda. É definida pelo Render. No Docker, sem ela, a API usa a 8080 |

A validade do JWT, de 15 minutos, é fixa em [JwtOpcoes.cs](src/Chamados.Api/Autenticacao/JwtOpcoes.cs). Se você mudá-la, atualize também os testes e os textos que citam esse prazo.

## Autenticação

1. O login retorna um **JWT**, que vale 15 minutos, e um **refresh token**.
2. O JWT é enviado em todas as rotas protegidas.
3. Antes de o JWT expirar, use o refresh token em `POST /auth/refresh` para receber outro. Isso pode ser feito até a sessão terminar, 8 horas depois do login.

A cada requisição com JWT, a API confere no banco a sessão, a situação e o perfil do usuário. Por isso, **logout, desativação e troca de perfil valem já na próxima requisição**.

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
| 401 | Login inválido, sessão encerrada ou JWT ausente, inválido ou expirado |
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

O primeiro comando roda os testes, e o segundo remove os contêineres usados por eles. Os testes de integração usam a API completa e um PostgreSQL temporário, separado do banco local e do Neon. Veja [o que cada arquivo testa](docs/ARQUITETURA.md#testes).

## Mudar a estrutura do banco

1. Altere as classes em `Dominio` ou o `Dados/AppDbContext.cs`.
2. Crie uma migration. No Windows, use o PowerShell na pasta do projeto e troque `NomeDaMudanca`:

   ```powershell
   docker run --rm -v "${PWD}:/codigo" -v /codigo/src/Chamados.Api/obj -v /codigo/src/Chamados.Api/bin -w /codigo -e ConnectionStrings__Padrao="Host=nenhum" mcr.microsoft.com/dotnet/sdk:10.0 bash -c "dotnet restore src/Chamados.Api && dotnet tool restore && dotnet ef migrations add NomeDaMudanca -p src/Chamados.Api -o Dados/Migrations"
   ```

   As opções `-v` que terminam em `obj` e `bin` evitam que o Docker altere essas pastas no Windows. Sem elas, o VS Code pode mostrar o erro `NETSDK1064`. Se isso acontecer, rode `dotnet restore Chamados.slnx --force`.

3. Confira o arquivo criado em `src/Chamados.Api/Dados/Migrations`.
4. Rode os testes e suba a API local, que aplica a migration ao iniciar.
5. Antes de publicar, aplique a mudança no Neon manualmente e atualize o [banco/conferir.sql](banco/conferir.sql).

Não edite nem renomeie uma migration que já foi aplicada. Para corrigir algo, crie outra.

## Usar o banco do Neon

O banco do Neon já tem as tabelas, então a API **não aplica migrations** nele (`APLICAR_MIGRATIONS=false`).

1. No painel do Neon, abra **Connect** e copie o host e o nome do banco.
2. No `.env`, preencha `PGHOST`, `PGDATABASE`, `PGUSER` e `PGPASSWORD`.
3. Confira se o banco é compatível. Este comando só lê o banco e não mostra dados dos usuários:

   ```bash
   docker compose -f docker-compose.neon.yml run --rm conferir
   ```

4. Corrija os problemas encontrados. Se faltar a tabela `sessoes`, necessária para o login, execute [banco/criar-sessoes.sql](banco/criar-sessoes.sql) com o usuário dono do banco. Leia o comentário no fim do arquivo sobre a permissão do usuário da API.
5. Se a API local estiver rodando, pare-a com `docker compose down`, pois as duas usam a mesma porta.
6. Suba a API:

   ```bash
   docker compose -f docker-compose.neon.yml up --build -d
   ```

Se não houver nenhum gestor no banco, a API **cria o primeiro ao iniciar**, com os dados do `.env`.

As migrations continuam no projeto porque criam as tabelas do banco local e dos testes. Veja como [mudar a estrutura do banco](#mudar-a-estrutura-do-banco).

### Se o banco estiver vazio

Use `APLICAR_MIGRATIONS=true` no `.env` (no Render, `Banco__AplicarMigrations`). O usuário do banco precisa poder criar tabelas. **Não use `true` se as tabelas tiverem sido criadas sem as migrations:** a API tentaria criá-las de novo e não iniciaria.

Se o usuário não puder criar tabelas, mantenha `false` e siga estes passos:

1. Gere o script SQL das migrations. No Windows, use o PowerShell:

   ```powershell
   docker run --rm -v "${PWD}:/codigo" -v /codigo/src/Chamados.Api/obj -v /codigo/src/Chamados.Api/bin -w /codigo -e ConnectionStrings__Padrao="Host=nenhum" mcr.microsoft.com/dotnet/sdk:10.0 bash -c "dotnet restore src/Chamados.Api && dotnet tool restore && dotnet ef migrations script --idempotent -p src/Chamados.Api -o migrations.sql"
   ```

2. Execute o `migrations.sql` no Neon com o usuário dono do banco.
3. Dê ao usuário da API permissão de leitura e escrita nas tabelas e rode o `conferir` para verificar se falta algo.

## Publicar no Render

O `render.yaml` define o serviço, e o workflow `.github/workflows/ci.yml` roda os testes e gera a imagem Docker a cada push na `main` e em cada pull request.

1. Envie o projeto para um repositório no GitHub.
2. No Render, crie um **Blueprint** a partir desse repositório.
3. Preencha as variáveis pedidas: os dados do Neon e o e-mail e a senha do primeiro gestor. O Render gera a chave do JWT.

O Render usa `/health` para saber se a API está no ar. Depois da configuração inicial, cada push na `main` só é publicado se as verificações do GitHub Actions passarem.
