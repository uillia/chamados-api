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
        seguranca -->|confere o usuário| servico
        servico --> ef[AppDbContext]
        usuarios --> ef
    end

    ef --> banco[(PostgreSQL)]
```

- **Controllers** definem as rotas e quem pode acessá-las.
- **`AutenticacaoServico`** cuida do cadastro, do login e da renovação do JWT.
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
│   │   ├── Enums.cs            perfis de acesso
│   │   └── Erros.cs            exceções esperadas
│   ├── Dados/
│   │   ├── AppDbContext.cs         tabela e tamanhos das colunas
│   │   ├── ConversorPerfil.cs      converte os perfis entre a API e o banco
│   │   └── ConexaoPostgres.cs      monta a conexão com o banco
│   ├── Contratos/              JSON de entrada e saída, validação e paginação
│   ├── Controllers/
│   │   ├── ApiController.cs        classe base
│   │   ├── AuthController.cs       rotas /auth
│   │   └── UsuariosController.cs   rotas /usuarios
│   ├── Autenticacao/
│   │   ├── AutenticacaoServico.cs     cadastro, login e renovação
│   │   ├── TokenServico.cs            gera o JWT e o refresh token e valida o refresh
│   │   ├── ConfiguracaoJwtBearer.cs   valida o JWT e confere a sessão e o usuário
│   │   └── JwtOpcoes.cs               opções do JWT
│   ├── Infra/                  erros e documentação OpenAPI
│   └── wwwroot/
│       └── swagger-auth.js     envia e renova o JWT no Swagger
├── tests/Chamados.Testes/      testes de integração
├── docs/                       documentação
├── .github/workflows/ci.yml    testes e build no GitHub Actions
├── Dockerfile                  imagem de produção
├── docker-compose.yml          API, conectada a um banco que já existe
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
| 5. Autenticação | Se houver um JWT, valida o token e o prazo da sessão e consulta o usuário no banco |
| 6. Autorização | Verifica se a rota exige login ou um perfil específico. Pode responder 401 ou 403 |
| 7. Controller | Valida os dados (400) e executa a ação |

**Por padrão, a API exige login.** Só ficam livres as rotas marcadas com `AllowAnonymous`: `/auth/*`, `/health`, `/health/ready`, `/openapi/v1.json` e `/`, que redireciona para o Swagger. Os arquivos da etapa 4 também são públicos. Por isso, sem um JWT válido, uma rota que não existe responde 401. Com ele, responde 404.

## Autenticação e sessões

Há dois tipos de token:

| | JWT | Refresh token |
| --- | --- | --- |
| **Para que serve** | Acessar as rotas protegidas | Renovar o JWT e sair |
| **Validade** | 15 minutos, sem tolerância | A mesma da sessão: 8 horas por padrão |
| **O que é** | JWT com os dados do usuário | JWT com o id do usuário e outro público (`aud`) |
| **No banco** | Não é salvo | Não é salvo |

```mermaid
sequenceDiagram
    participant C as Cliente
    participant A as API
    participant B as Banco
    C->>A: POST /auth/login (e-mail e senha)
    A->>B: Busca o usuário
    A-->>C: JWT (15 min) + refresh token
    C->>A: GET /usuarios (JWT)
    A->>B: O usuário está ativo? Qual é o perfil?
    A-->>C: 200
    Note over C,A: 15 minutos depois da emissão do JWT
    C->>A: GET /usuarios (mesmo JWT)
    A-->>C: 401, codigo = token_expirado
    C->>A: POST /auth/refresh (refresh token)
    A->>B: O usuário está ativo?
    A-->>C: Novo JWT (15 min)
```

### Validação do JWT

A API confere, nesta ordem:

1. **O token:** assinatura, algoritmo, emissor, público e validade.
2. **A sessão:** a data em `sessao_exp` não pode ter passado.
3. **O usuário:** ele precisa existir no banco e estar ativo.
4. **O perfil:** o do banco substitui o que está no token.

As etapas 3 e 4 usam a mesma consulta ao banco em cada requisição com JWT. Com isso, algumas mudanças valem já na próxima requisição:

| Ação | Efeito na próxima requisição |
| --- | --- |
| Logout | Nenhum. O cliente precisa apagar os tokens, que valem até vencer |
| Desativar o usuário | Ele perde o acesso. Se for reativado, os tokens dele que ainda estiverem no prazo voltam a valer |
| Mudar o perfil | O novo perfil vale mesmo com um JWT antigo |

**O logout não cancela os tokens** porque eles não ficam no banco. Quem tiver uma cópia do refresh token pode renovar o acesso até a sessão terminar. Para cancelar os tokens no logout, seria preciso guardar as sessões, por exemplo, em uma tabela.

### Proteções

- **Tipos de token:** os dois usam a mesma chave, mas têm públicos diferentes. Por isso, um não pode ser usado no lugar do outro.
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

A API usa só a tabela `usuarios`, que já precisa existir. **Ela não cria nem altera tabelas.** As outras tabelas do banco ainda não são usadas.

| Coluna | Tipo | Descrição |
| --- | --- | --- |
| `id` | `bigint` | Chave primária, gerada pelo banco |
| `nome` | `varchar(150)` | Nome completo. O cadastro pela API aceita até 120 caracteres |
| `email` | `varchar(254)` | Índice único em `lower(email)` (`uq_usuarios_email`). A API salva em minúsculas e aceita até 200 caracteres |
| `senha_hash` | `varchar(255)` | Hash da senha |
| `perfil` | `varchar(20)` | `SOLICITANTE`, `TECNICO` ou `ADMIN` |
| `ativo` | `boolean` | `false` se o usuário estiver desativado |

Nenhuma coluna aceita nulo. Os usuários não são apagados pela API, só desativados. O índice único impede e-mails repetidos mesmo em cadastros simultâneos.

O [ConversorPerfil.cs](../src/Chamados.Api/Dados/ConversorPerfil.cs) converte os perfis:

| Na API | No banco |
| --- | --- |
| `Solicitante` | `SOLICITANTE` |
| `Tecnico` | `TECNICO` |
| `Gestor` | `ADMIN` |

## O que acontece ao iniciar

1. A API confere as opções do JWT.
2. Começa a receber requisições.

Ao iniciar, **a API não acessa o banco nem cria tabelas ou usuários**. A tabela descrita acima já precisa existir. Para verificar a conexão, use `/health/ready`, que não confere a estrutura da tabela.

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
- **Eventos:** cadastro, login aceito ou recusado e alteração de usuário. Esses registros usam ids, e não nomes ou e-mails.

Para encontrar no log uma requisição que deu erro, use a segunda parte do `traceId` da resposta. Se ele for `00-77e1e130c5f9852de803c7f4366dfd2b-e9d8ad6e9bfc7a64-00`, por exemplo:

```bash
docker compose logs api | grep 77e1e130c5f9852de803c7f4366dfd2b
```

No PowerShell, troque `grep` por `Select-String`.

## Testes

Os testes de integração executam a API inteira na memória e usam um PostgreSQL de verdade. Cada execução cria um banco temporário, com um gestor e uma cópia da tabela `usuarios` do banco de produção, e o apaga no final. **Se a tabela mudar em produção, atualize também a cópia, em `ApiFabrica.cs`.** Nos testes, os ids começam em 3 bilhões, para detectar o uso de `int` no lugar de `long`.

| Arquivo | O que testa |
| --- | --- |
| `AuthTestes.cs` | Cadastro, login, validade e tipos de token, renovação, logout, desativação, perfis no banco, troca de perfil e rotas públicas |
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
- cancelamento dos tokens no logout;
- configuração de CORS, necessária para que um site em outro endereço acesse a API pelo navegador.
