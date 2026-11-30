# Arquitetura

Este documento explica como a API funciona por dentro. Para instalar e configurar, veja o [README](../README.md). Para usar as rotas, veja a [referência da API](API.md).

## Conteúdo

- [Visão geral](#visão-geral)
- [Estrutura do projeto](#estrutura-do-projeto)
- [Caminho de uma requisição](#caminho-de-uma-requisição)
- [Autenticação e sessões](#autenticação-e-sessões)
- [Perfis de acesso](#perfis-de-acesso)
- [Banco de dados](#banco-de-dados)
- [O que acontece ao iniciar](#o-que-acontece-ao-iniciar)
- [Tratamento de erros](#tratamento-de-erros)
- [Logs](#logs)
- [Testes](#testes)
- [Limites atuais](#limites-atuais)

## Visão geral

A API é um **monólito em camadas**: uma única aplicação, com pastas separadas por responsabilidade.

```mermaid
flowchart LR
    cliente[Cliente ou Swagger] -->|HTTP + JWT| seguranca

    subgraph api[API ASP.NET Core]
        seguranca[Autenticação e autorização] --> auth[AuthController]
        seguranca --> usuarios[UsuariosController]
        auth --> servico[AutenticacaoServico]
        seguranca -->|confere a sessão| servico
        servico --> ef[AppDbContext]
        usuarios --> ef
    end

    ef --> banco[(PostgreSQL)]
```

- **Controllers** definem as rotas e quem pode acessá-las.
- **`AutenticacaoServico`** cuida do cadastro, do login e das sessões.
- **`UsuariosController`** usa o `AppDbContext` diretamente, porque as operações são simples. Não há uma camada de repositórios: o `DbSet` e o `SaveChangesAsync`, do EF Core, fazem esse papel.
- **Contratos (DTOs)** definem o JSON que entra e sai. Eles ficam separados das entidades para que ninguém escolha o próprio perfil no cadastro e o hash da senha nunca apareça nas respostas.
- **Injeção de dependência:** as classes recebem pelo construtor aquilo de que precisam. Os serviços são registrados no `Program.cs`.

## Estrutura do projeto

```text
chamados-api/
├── src/Chamados.Api/
│   ├── Program.cs              registra os serviços e monta o pipeline
│   ├── appsettings.json        configurações que não são segredo
│   ├── Dominio/
│   │   ├── Usuario.cs          entidade da tabela usuarios
│   │   ├── Sessao.cs           entidade da tabela sessoes
│   │   ├── Enums.cs            perfis de acesso
│   │   └── Erros.cs            exceções esperadas
│   ├── Dados/
│   │   ├── AppDbContext.cs         tabelas, tamanhos, índices e relacionamentos
│   │   ├── ConexaoPostgres.cs      monta a conexão com o banco
│   │   ├── InicializadorBanco.cs   aplica migrations e cria o primeiro gestor
│   │   └── Migrations/             versões da estrutura do banco
│   ├── Contratos/              JSON de entrada e saída, validação e paginação
│   ├── Controllers/
│   │   ├── ApiController.cs        classe base
│   │   ├── AuthController.cs       rotas /auth
│   │   └── UsuariosController.cs   rotas /usuarios
│   ├── Autenticacao/
│   │   ├── AutenticacaoServico.cs     cadastro, login, renovação e logout
│   │   ├── TokenServico.cs            gera o JWT e o refresh token
│   │   ├── ConfiguracaoJwtBearer.cs   valida o JWT e confere a sessão
│   │   └── JwtOpcoes.cs               opções do JWT
│   ├── Infra/                  erros e documentação OpenAPI
│   └── wwwroot/
│       └── swagger-auth.js     envia e renova o JWT no Swagger
├── tests/Chamados.Testes/      testes de integração
├── banco/                      scripts SQL para usar um banco que já existe
├── docs/                       documentação
├── .github/workflows/ci.yml    testes e build no GitHub Actions
├── Dockerfile                  imagem de produção
├── docker-compose.yml          API e banco locais
├── docker-compose.neon.yml     API com o banco do Neon e verificação do banco
├── docker-compose.testes.yml   testes com um banco temporário
└── render.yaml                 publicação no Render
```

Para estudar o código, comece pelo [Program.cs](../src/Chamados.Api/Program.cs). O topo do arquivo sugere uma ordem de leitura.

## Caminho de uma requisição

Cada requisição passa pelas etapas abaixo, na ordem definida no `Program.cs`:

| Etapa | O que faz |
| --- | --- |
| 1. Log | Registra o método, o caminho, o status e a duração |
| 2. Tratamento de exceções | Transforma as exceções das próximas etapas em Problem Details |
| 3. Páginas de status | Inclui um corpo nos erros que viriam vazios |
| 4. Arquivos e Swagger | Entrega a página do Swagger e seus arquivos, sem passar pelas próximas etapas |
| 5. Autenticação | Se houver um JWT, valida o token e confere a sessão no banco |
| 6. Autorização | Verifica se a rota exige login ou um perfil específico. Pode responder 401 ou 403 |
| 7. Controller | Valida os dados (400) e executa a ação |

**Por padrão, a API exige login.** Só ficam livres as rotas marcadas com `AllowAnonymous`: `/auth/*`, `/health`, `/health/ready`, `/openapi/v1.json` e `/`, que redireciona para o Swagger. Os arquivos da etapa 4 também são públicos. Por isso, sem um JWT válido, uma rota que não existe responde 401. Com ele, responde 404.

## Autenticação e sessões

Há dois tipos de token:

| | JWT | Refresh token |
| --- | --- | --- |
| **Para que serve** | Acessar as rotas protegidas | Renovar o JWT e sair |
| **Validade** | 15 minutos, sem tolerância | A mesma da sessão: 8 horas por padrão |
| **O que é** | Dados do usuário assinados com HMAC-SHA256 | 256 bits aleatórios |
| **No banco** | Não é salvo | Só o hash SHA-256 |

```mermaid
sequenceDiagram
    participant C as Cliente
    participant A as API
    participant B as Banco
    C->>A: POST /auth/login (e-mail e senha)
    A->>B: Busca o usuário e cria a sessão
    A-->>C: JWT (15 min) + refresh token
    C->>A: GET /usuarios (JWT)
    A->>B: A sessão ainda vale? Qual é o perfil?
    A-->>C: 200
    Note over C,A: 15 minutos depois da emissão do JWT
    C->>A: GET /usuarios (mesmo JWT)
    A-->>C: 401, codigo = token_expirado
    C->>A: POST /auth/refresh (refresh token)
    A->>B: A sessão ainda vale?
    A-->>C: Novo JWT (15 min)
```

### Validação do JWT

A API confere, nesta ordem:

1. **O token:** assinatura, algoritmo, emissor, público e validade.
2. **A sessão:** ela precisa existir no banco, estar no prazo e ser do usuário do token, que precisa estar ativo.
3. **O perfil:** o do banco substitui o que está no token.

A etapa 2 acrescenta uma consulta ao banco em cada requisição com JWT. Em troca, as mudanças valem já na próxima requisição:

| Ação | Efeito na próxima requisição |
| --- | --- |
| Logout | Os JWTs daquela sessão param de funcionar. As outras sessões do usuário continuam |
| Desativar o usuário | Todas as sessões dele são apagadas. Se for reativado, precisa fazer login de novo |
| Mudar o perfil | O novo perfil vale mesmo com um JWT antigo |

### Proteções

- **Senhas:** são salvas como hash, com o `PasswordHasher` do ASP.NET Core, que usa um salt aleatório para cada senha.
- **E-mails cadastrados:** o login responde com a mesma mensagem se o e-mail não existir, a senha estiver errada ou o usuário estiver desativado. Quando o e-mail não existe, a API verifica um hash fictício para dificultar a descoberta pelo tempo de resposta. O cadastro, porém, informa quando um e-mail já existe (409).
- **Perfil no cadastro:** todo cadastro cria um `Solicitante`. Um campo `perfil` enviado pelo cliente é ignorado.
- **Segredos:** ficam em variáveis de ambiente. A API não inicia se a chave do JWT tiver menos de 32 caracteres.
- **Contêiner:** a API roda com um usuário sem privilégios de administrador.

## Perfis de acesso

| Ação | Solicitante | Técnico | Gestor |
| --- | --- | --- | --- |
| Entrar, renovar o JWT e sair | Sim | Sim | Sim |
| Listar usuários | Não | Não | Sim |
| Mudar perfil, ativar ou desativar usuários | Não | Não | Sim, exceto a própria conta |

O gestor não pode alterar a própria conta, para não perder o acesso por engano. Essa tentativa gera um erro 422.

## Banco de dados

```mermaid
erDiagram
    usuarios ||--o{ sessoes : possui
    usuarios {
        integer id PK
        varchar nome
        varchar email UK
        varchar senha_hash
        varchar perfil
        boolean ativo
    }
    sessoes {
        uuid id PK
        integer usuario_id FK
        varchar token_hash UK
        timestamptz criado_em
        timestamptz expira_em
    }
```

Nenhuma coluna aceita nulo. As datas estão em UTC.

### Tabela `usuarios`

| Coluna | Tipo | Descrição |
| --- | --- | --- |
| `id` | `integer` | Chave primária, gerada pelo banco |
| `nome` | `varchar(120)` | Nome completo |
| `email` | `varchar(200)` | Salvo em minúsculas, com índice único (`ix_usuarios_email`) |
| `senha_hash` | `varchar(500)` | Hash da senha |
| `perfil` | `varchar(20)` | `Solicitante`, `Tecnico` ou `Gestor`, salvo como texto |
| `ativo` | `boolean` | `false` se o usuário estiver desativado |

Os usuários não são apagados pela API, só desativados. O índice único impede e-mails repetidos mesmo em cadastros simultâneos.

### Tabela `sessoes`

| Coluna | Tipo | Descrição |
| --- | --- | --- |
| `id` | `uuid` | Chave primária (UUID v7), gerada pela API |
| `usuario_id` | `integer` | Usuário da sessão, com índice (`ix_sessoes_usuario_id`) |
| `token_hash` | `varchar(64)` | Hash do refresh token, com índice único (`ix_sessoes_token_hash`) |
| `criado_em` | `timestamptz` | Data do login |
| `expira_em` | `timestamptz` | Data em que a sessão deixa de valer |

- Cada login cria uma linha. O logout apaga a linha daquela sessão.
- Se um usuário for apagado diretamente no banco, as sessões dele também são apagadas (`ON DELETE CASCADE`).
- As sessões vencidas de um usuário são apagadas quando ele faz login de novo. Até lá, continuam na tabela, mas não dão acesso.

### Migrations

A estrutura do banco é criada pela migration `Inicial`, em `src/Chamados.Api/Dados/Migrations`. O EF Core registra as migrations aplicadas na tabela `__EFMigrationsHistory`.

| Ambiente | Aplica migrations ao iniciar? |
| --- | --- |
| Local e testes | Sim |
| Neon e Render | Não, porque o banco já tem as tabelas |

Veja no README como [criar uma migration](../README.md#mudar-a-estrutura-do-banco).

## O que acontece ao iniciar

1. A API confere as opções do JWT.
2. Se `Banco__AplicarMigrations` for `true`, aplica as migrations pendentes. Esse é o padrão quando a variável não é definida.
3. Se não houver nenhum usuário com o perfil `Gestor`, mesmo desativado, tenta criar o primeiro com os dados de `Gestor__Nome`, `Gestor__Email` e `Gestor__Senha`.
4. Começa a receber requisições.

No passo 3, o gestor não é criado em dois casos:

- **Faltam o e-mail ou a senha:** a API registra um aviso no log.
- **O e-mail já pertence a outro usuário:** a API registra um erro no log e não muda o perfil dele, pois a conta pode ser de outra pessoa.

Nos dois casos, a API inicia normalmente, mas sem um gestor.

## Tratamento de erros

As classes lançam exceções, e o [TratadorDeErros.cs](../src/Chamados.Api/Infra/TratadorDeErros.cs) as converte em Problem Details:

| Exceção | Status | Exemplo |
| --- | --- | --- |
| `NaoAutenticadoException` | 401 | Senha errada |
| `NaoEncontradoException` | 404 | Usuário não existe |
| `ConflitoException` | 409 | E-mail já cadastrado |
| `RegraVioladaException` | 422 | Gestor tentou alterar a própria conta |
| Qualquer outra exceção não prevista | 500 | Falha na conexão com o banco |

Os erros de validação (400), de JWT (401) e de perfil (403) são gerados pelo ASP.NET Core e usam o mesmo formato. No erro 500, a resposta não mostra detalhes internos, que ficam só no log.

A lista completa, com o que fazer em cada caso, está na [referência da API](API.md#erros).

## Logs

Os logs saem no console, com um JSON por linha e horário em UTC. Para acompanhá-los:

```bash
docker compose logs -f api
```

- **Requisições:** a API registra método, caminho, status e duração. Cabeçalhos, corpos e parâmetros da URL ficam de fora, para não expor senhas e tokens. As rotas `/health` e `/health/ready` não geram esse registro.
- **Eventos:** cadastro, login aceito ou recusado, alteração de usuário e criação do primeiro gestor. Esses registros usam ids, e não nomes ou e-mails.

Para encontrar no log uma requisição que deu erro, use a segunda parte do `traceId` da resposta. Se ele for `00-77e1e130c5f9852de803c7f4366dfd2b-e9d8ad6e9bfc7a64-00`, por exemplo:

```bash
docker compose logs api | grep 77e1e130c5f9852de803c7f4366dfd2b
```

No PowerShell, troque `grep` por `Select-String`.

## Testes

Os testes de integração executam a API inteira na memória e usam um PostgreSQL de verdade. Cada execução cria um banco temporário com as migrations e o apaga no final.

| Arquivo | O que testa |
| --- | --- |
| `AuthTestes.cs` | Cadastro, login, validade do JWT, renovação, logout, desativação, troca de perfil e rotas públicas |
| `UsuariosTestes.cs` | Permissões, filtros, paginação, validação e erros das rotas de usuários |
| `DocumentacaoTestes.cs` | Se o OpenAPI descreve todas as rotas, respostas, parâmetros e campos |
| `ApiFabrica.cs` e `ClienteApi.cs` | Código de apoio: iniciam a API, criam usuários e enviam requisições |

Para testar a expiração sem esperar 15 minutos, os testes geram tokens com data de emissão no passado. Um JWT emitido há 14min30s é aceito, e um emitido há 15min02s é recusado.

Se você adicionar ou remover uma rota, atualize também a quantidade esperada em `DocumentacaoTestes.cs`.

## Limites atuais

A API ainda não tem:

- rotas protegidas para solicitantes e técnicos;
- limite de tentativas de login;
- confirmação de e-mail, troca ou recuperação de senha;
- troca do refresh token a cada renovação: ele continua o mesmo durante toda a sessão;
- limpeza automática das sessões vencidas de quem não volta a fazer login;
- configuração de CORS, necessária para que um site em outro endereço acesse a API pelo navegador.
