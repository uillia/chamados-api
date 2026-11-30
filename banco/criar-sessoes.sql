-- Cria a tabela dos logins ativos. Use só se banco/conferir.sql avisar que "sessoes" não existe.
-- Execute com o usuário dono do banco, por exemplo, no SQL Editor do Neon.
-- A estrutura é a mesma da migration Inicial. Se a tabela já existir, o script falha sem mudar nada.

BEGIN;

CREATE TABLE sessoes (
    id         uuid NOT NULL,
    usuario_id integer NOT NULL,
    token_hash character varying(64) NOT NULL,
    criado_em  timestamp with time zone NOT NULL,
    expira_em  timestamp with time zone NOT NULL,
    CONSTRAINT pk_sessoes PRIMARY KEY (id),
    CONSTRAINT fk_sessoes_usuarios_usuario_id
        FOREIGN KEY (usuario_id) REFERENCES usuarios (id) ON DELETE CASCADE
);

CREATE UNIQUE INDEX ix_sessoes_token_hash ON sessoes (token_hash);
CREATE INDEX ix_sessoes_usuario_id ON sessoes (usuario_id);

-- Se o dono da tabela não for o usuário da API (PGUSER no .env), tire os traços da linha abaixo
-- e troque usuario_da_api pelo nome dele:
-- GRANT SELECT, INSERT, DELETE ON sessoes TO usuario_da_api;

COMMIT;
