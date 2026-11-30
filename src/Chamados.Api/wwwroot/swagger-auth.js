// Mantém o login no Swagger: guarda os tokens de /auth/login e renova o JWT de 15 minutos
// antes de cada chamada. Fica tudo em memória, então recarregar a página encerra o uso aqui.
window.chamadosAuth = (() => {
  const MARGEM_MS = 30000;
  let sessao = null;
  let renovacao = null;

  const ehRota = (url, rota) => new URL(url, location.origin).pathname === rota;

  const guardar = (dados) => {
    sessao = {
      token: dados.token,
      refreshToken: dados.refreshToken,
      venceEm: Date.now() + dados.expiraEmSegundos * 1000,
    };
  };

  const renovar = async () => {
    const usada = sessao;
    const resposta = await fetch('/auth/refresh', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ refreshToken: usada.refreshToken }),
    });
    // Ignora o resultado se houve outro login ou logout durante a renovação.
    if (sessao !== usada) return;
    if (resposta.ok) guardar(await resposta.json());
    else if (resposta.status === 401) sessao = null;
  };

  return {
    async antes(requisicao) {
      const publica = new URL(requisicao.url, location.origin).pathname.startsWith('/auth/');
      if (!sessao || publica || requisicao.loadSpec) return requisicao;

      if (Date.now() > sessao.venceEm - MARGEM_MS) {
        // Chamadas simultâneas aguardam a mesma renovação.
        renovacao ??= renovar().finally(() => { renovacao = null; });
        await renovacao;
      }
      if (sessao) requisicao.headers.Authorization = `Bearer ${sessao.token}`;
      return requisicao;
    },

    depois(resposta) {
      if (resposta.ok && (ehRota(resposta.url, '/auth/login') || ehRota(resposta.url, '/auth/refresh'))) {
        guardar(JSON.parse(resposta.text));
      } else if (resposta.ok && ehRota(resposta.url, '/auth/logout')) {
        sessao = null;
      }
      return resposta;
    },
  };
})();
