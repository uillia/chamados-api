-- Confere se um banco que já existe é compatível com a API.
-- Só lê: a transação é READ ONLY e termina com ROLLBACK. Não mostra nomes, e-mails nem senhas.
-- Use o mesmo usuário da API, porque as permissões dele também são conferidas:
--   docker compose -f docker-compose.neon.yml run --rm conferir
-- As linhas que começam com \ são comandos do psql e não funcionam no SQL Editor do Neon.

\set ON_ERROR_STOP on
\pset footer off
\set QUIET on

BEGIN READ ONLY;

\echo
\echo '1. ESTRUTURA E PERMISSOES'

-- O que a API espera. Para textos, "tamanho" é o mínimo necessário (text sempre serve).
WITH esperado (tabela, coluna, tipo, tamanho, aceita_nulo) AS (
    VALUES
    ('usuarios', 'id', 'integer', NULL::int, false),
    ('usuarios', 'nome', 'texto', 120, false),
    ('usuarios', 'email', 'texto', 200, false),
    ('usuarios', 'senha_hash', 'texto', 84, false),
    ('usuarios', 'perfil', 'texto', 11, false),
    ('usuarios', 'ativo', 'boolean', NULL, false),
    ('sessoes', 'id', 'uuid', NULL, false),
    ('sessoes', 'usuario_id', 'integer', NULL, false),
    ('sessoes', 'token_hash', 'texto', 64, false),
    ('sessoes', 'criado_em', 'timestamp with time zone', NULL, false),
    ('sessoes', 'expira_em', 'timestamp with time zone', NULL, false)
),
permissao (tabela, acao) AS (
    VALUES
    ('usuarios', 'SELECT'), ('usuarios', 'INSERT'), ('usuarios', 'UPDATE'),
    ('sessoes', 'SELECT'), ('sessoes', 'INSERT'), ('sessoes', 'DELETE')
),
tabela AS (
    SELECT nome, to_regclass(nome) AS oid FROM (SELECT DISTINCT tabela AS nome FROM esperado) t
),
-- pg_catalog mostra as colunas mesmo quando o usuário não tem permissão na tabela.
atual AS (
    SELECT t.nome AS tabela, t.oid, a.attnum, a.attname::text AS coluna, a.attnotnull, a.atthasdef, a.attidentity,
           a.attgenerated, format_type(a.atttypid, a.atttypmod) AS tipo_completo,
           CASE WHEN a.atttypid IN ('text'::regtype, 'varchar'::regtype) THEN 'texto'
                ELSE format_type(a.atttypid, NULL) END AS tipo,
           CASE WHEN a.atttypid = 'varchar'::regtype AND a.atttypmod > 0 THEN a.atttypmod - 4 END AS tamanho
    FROM tabela t
    JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum > 0 AND NOT a.attisdropped
),
problema (tabela, problema) AS (
    SELECT nome, 'a tabela não existe ou está fora do search_path' FROM tabela WHERE oid IS NULL
    UNION ALL
    SELECT e.tabela, format('falta a coluna %s', e.coluna)
    FROM esperado e JOIN tabela t ON t.nome = e.tabela AND t.oid IS NOT NULL
    LEFT JOIN atual a USING (tabela, coluna) WHERE a.coluna IS NULL
    UNION ALL
    SELECT e.tabela, format('%s é %s, mas a API espera %s', e.coluna, a.tipo_completo, e.tipo)
    FROM esperado e JOIN atual a USING (tabela, coluna) WHERE a.tipo <> e.tipo
    UNION ALL
    SELECT e.tabela, format('%s aceita até %s caracteres, mas a API precisa de %s', e.coluna, a.tamanho, e.tamanho)
    FROM esperado e JOIN atual a USING (tabela, coluna) WHERE e.tipo = 'texto' AND a.tamanho < e.tamanho
    UNION ALL
    SELECT e.tabela, format(
        CASE WHEN e.aceita_nulo THEN '%s é obrigatória, mas precisa aceitar nulo'
             ELSE '%s aceita nulo, mas deveria ser obrigatória' END, e.coluna)
    FROM esperado e JOIN atual a USING (tabela, coluna) WHERE e.aceita_nulo = a.attnotnull
    UNION ALL
    SELECT a.tabela, format('a coluna extra %s é obrigatória e não tem valor padrão; a API não a preenche', a.coluna)
    FROM atual a LEFT JOIN esperado e USING (tabela, coluna)
    WHERE e.coluna IS NULL AND a.attnotnull AND NOT a.atthasdef AND a.attidentity = '' AND a.attgenerated = ''
    UNION ALL
    SELECT tabela, 'o banco não gera o id automaticamente'
    FROM atual WHERE coluna = 'id' AND tabela <> 'sessoes' AND NOT atthasdef AND attidentity = ''
    UNION ALL
    SELECT tabela, 'falta permissão para usar a sequência do id'
    FROM atual
    WHERE coluna = 'id' AND atthasdef AND attidentity = ''
      AND pg_get_serial_sequence(oid::regclass::text, 'id') IS NOT NULL
      AND NOT has_sequence_privilege(pg_get_serial_sequence(oid::regclass::text, 'id'), 'USAGE')
    UNION ALL
    SELECT p.tabela, format('o usuário %s não tem permissão de %s', current_user, p.acao)
    FROM permissao p JOIN tabela t ON t.nome = p.tabela AND t.oid IS NOT NULL
    WHERE NOT has_table_privilege(t.oid, p.acao)
    UNION ALL
    -- A API depende deste índice para impedir e-mails repetidos (RF01).
    SELECT 'usuarios', 'falta um índice único só na coluna email'
    FROM atual a
    WHERE a.tabela = 'usuarios' AND a.coluna = 'email' AND NOT EXISTS (
        SELECT 1 FROM pg_index i
        WHERE i.indrelid = a.oid AND i.indisunique AND i.indisvalid AND i.indpred IS NULL
          AND i.indnkeyatts = 1 AND i.indkey[0] = a.attnum)
)
SELECT count(*) = 0 AS estrutura_ok,
       coalesce(string_agg(format('  - %s: %s', tabela, problema), E'\n' ORDER BY tabela, problema), '') AS lista
FROM problema
\gset

\if :estrutura_ok
\echo '  OK: nenhum problema encontrado.'
\echo
\echo '2. DADOS QUE A API NAO CONSEGUE USAR (so a quantidade)'

WITH problema (texto, quantidade) AS (
    SELECT 'usuarios.perfil diferente de Solicitante, Tecnico e Gestor', count(*)
    FROM usuarios WHERE perfil NOT IN ('Solicitante', 'Tecnico', 'Gestor')
    UNION ALL
    SELECT 'usuarios.email com letras maiúsculas ou espaços nas pontas', count(*)
    FROM usuarios WHERE email <> lower(trim(email))
    UNION ALL
    -- Os hashes do ASP.NET Core Identity (V3) são Base64 e começam com AQAAAA. Os do bcrypt, com $2.
    SELECT 'usuarios.senha_hash em outro formato, como bcrypt (o login não funciona)', count(*)
    FROM usuarios WHERE senha_hash NOT LIKE 'AQAAAA%'
)
SELECT count(*) = 0 AS dados_ok,
       coalesce(string_agg(format('  - %s: %s', texto, quantidade), E'\n' ORDER BY texto), '') AS lista
FROM problema WHERE quantidade > 0
\gset

\if :dados_ok
\echo '  OK: nenhum problema encontrado.'
\else
\echo :lista
\endif

SELECT EXISTS (SELECT 1 FROM usuarios WHERE perfil = 'Gestor') AS tem_gestor
\gset
\echo
\echo '3. PRIMEIRO GESTOR'
\if :tem_gestor
\echo '  Ja existe um gestor. A API nao vai criar outro.'
\else
\echo '  Nao ha gestor. Ao iniciar, a API vai criar um com GESTOR_EMAIL e GESTOR_SENHA, se o e-mail estiver livre.'
\endif

\else
\echo :lista
\echo
\echo 'Corrija os itens acima e rode de novo. Os dados so sao conferidos quando a estrutura esta correta.'
\endif

ROLLBACK;
