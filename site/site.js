document.addEventListener("DOMContentLoaded", () => {
  const revealElements = document.querySelectorAll(".reveal");
  if (!("IntersectionObserver" in window)) {
    revealElements.forEach((el) => el.classList.add("is-visible"));
    return;
  }
  const revealObserver = new IntersectionObserver((entries, observer) => {
    entries.forEach((entry) => {
      if (entry.isIntersecting) {
        entry.target.classList.add("is-visible");
        observer.unobserve(entry.target);
      }
    });
  }, { root: null, rootMargin: "0px 0px -10% 0px", threshold: 0.1 });
  revealElements.forEach((el) => revealObserver.observe(el));

  /* Ao clicar em Início, Funções, Como começar ou Privacidade no menu (Home,
     Features, Getting started ou Privacy em en/), repete o efeito cascata na
     seção de destino. */
  document.querySelectorAll('a[href^="#"]').forEach((link) => {
    link.addEventListener("click", () => {
      const hash = link.getAttribute("href");
      if (!hash || hash === "#") return;
      const scope = hash === "#inicio" || hash === "#top"
        ? document.querySelector(".hero")
        : document.querySelector(hash);
      if (!scope) return;
      const targets = scope.querySelectorAll(".reveal");
      targets.forEach((el) => {
        revealObserver.unobserve(el);
        el.style.transition = "none";
        el.classList.remove("is-visible");
      });
      void scope.offsetWidth;
      targets.forEach((el) => {
        el.style.transition = "";
        revealObserver.observe(el);
      });
    });
  });
});

/* As versões publicadas no GitHub: quantas vezes o instalador foi baixado
   (somando todas), a versão mais nova ao lado dos botões de baixar e, em
   #novidades-lista, o que as últimas trouxeram. Sem resposta da API, as
   linhas continuam escondidas e as novidades ficam só com o link. As frases
   seguem a língua da página (lang do <html>). */
const RELEASES = "https://github.com/ArnoNeto1/midview/releases";
const english = document.documentElement.lang.startsWith("en");

buscarVersoes(1, [])
  .then((releases) => {
    mostrarDownloads(releases);
    const publicadas = releases
      .filter((r) => !r.draft && !r.prerelease && numeros(r.tag_name))
      .sort((a, b) => comparar(numeros(b.tag_name), numeros(a.tag_name)));
    if (!publicadas.length) return;
    mostrarVersao(publicadas[0]);
    mostrarNovidades(publicadas.slice(0, 5));
  })
  .catch(() => {});

/* O GitHub entrega a lista de 100 em 100: as versões mais antigas (e os
   downloads delas) vêm nas páginas seguintes, até 10. Se uma página depois
   da primeira falhar, fica o que já veio. */
function buscarVersoes(pagina, todas) {
  return fetch(`https://api.github.com/repos/ArnoNeto1/midview/releases?per_page=100&page=${pagina}`)
    .then((r) => (r.ok ? r.json() : Promise.reject(r.status)))
    .then((lista) => {
      const juntas = todas.concat(lista);
      return lista.length < 100 || pagina >= 10 ? juntas : buscarVersoes(pagina + 1, juntas);
    })
    .catch((erro) => (pagina > 1 ? todas : Promise.reject(erro)));
}

function mostrarDownloads(releases) {
  const total = releases.reduce((soma, r) => soma + r.assets.reduce((s, a) => s + a.download_count, 0), 0);
  if (!total) return;
  const item = document.getElementById("downloads");
  item.querySelector("span").textContent = english
    ? `Downloaded ${total.toLocaleString("en-US")} ${total === 1 ? "time" : "times"}`
    : `Já baixado ${total.toLocaleString("pt-BR")} ${total === 1 ? "vez" : "vezes"}`;
  item.hidden = false;
}

/* "Versão 0.0.71, de 25 de novembro de 2026", no alto e na chamada final. */
function mostrarVersao(release) {
  const versao = numeros(release.tag_name).join(".");
  const texto = english
    ? `Version ${versao}, released ${data(release.published_at)}`
    : `Versão ${versao}, de ${data(release.published_at)}`;
  const item = document.getElementById("versao");
  if (item) {
    const span = item.querySelector("span");
    span.textContent = texto;
    if (english) {
      span.append(" · ", link(RELEASES, "what's new (in Portuguese)"));
    }
    item.hidden = false;
  }
  const chamada = document.getElementById("versao-cta");
  if (chamada) {
    chamada.textContent = texto;
    chamada.hidden = false;
  }
}

/* Cada versão num cartão: o número, a data e as notas escritas para os
   professores, sem "Como atualizar" (as mesmas regras de ReleaseNotes.cs,
   que mostra o histórico na janela Sobre do programa). Só a mais nova vem
   aberta; as outras abrem com um clique. */
function mostrarNovidades(releases) {
  const lista = document.getElementById("novidades-lista");
  if (!lista) return;
  lista.replaceChildren(...releases.map((release, i) => {
    const cartao = document.createElement("details");
    cartao.className = "release";
    cartao.open = i === 0;
    const resumo = document.createElement("summary");
    const titulo = document.createElement("h3");
    titulo.textContent = `Versão ${numeros(release.tag_name).join(".")}`;
    const quando = document.createElement("span");
    quando.className = "release-date";
    quando.textContent = data(release.published_at);
    titulo.append(" ", quando);
    resumo.append(titulo);
    const notas = blocos(release.body || "");
    cartao.append(resumo, ...(notas.length ? notas : [elemento("p", "Sem notas para esta versão.")]));
    return cartao;
  }));
}

/* O Markdown das notas: títulos (##), listas (- e 1.), citações (>),
   **negrito**, `código` e [links](...) como texto. */
function blocos(markdown) {
  const saida = [];
  let paragrafo = [];
  let lista = null;
  let fora = false;
  const fecharParagrafo = () => {
    if (paragrafo.length) saida.push(elemento("p", paragrafo.join(" ")));
    paragrafo = [];
  };
  const fecharTudo = () => {
    fecharParagrafo();
    lista = null;
  };
  for (const bruta of markdown.replace(/\r\n/g, "\n").split("\n")) {
    let linha = bruta.trim();
    if (linha.startsWith("#")) {
      fecharTudo();
      const titulo = linha.replace(/^#+/, "").trim();
      fora = /^como atualizar/i.test(titulo);
      if (!fora && titulo && !/^(novidades|novidade|o que mudou)$/i.test(titulo)) saida.push(elemento("h4", titulo));
      continue;
    }
    if (fora) continue;
    if (!linha) {
      fecharTudo();
      continue;
    }
    if (linha.startsWith(">")) {
      linha = linha.replace(/^>+/, "").trim();
      if (!linha) continue;
    }
    const marcador = /^[-*]\s+(.*)$/.exec(linha);
    const numero = /^\d+[.)]\s+(.*)$/.exec(linha);
    if (marcador || numero) {
      fecharParagrafo();
      const tipo = marcador ? "ul" : "ol";
      if (!lista || lista.tagName.toLowerCase() !== tipo) {
        lista = document.createElement(tipo);
        saida.push(lista);
      }
      lista.append(elemento("li", (marcador || numero)[1]));
      continue;
    }
    if (!paragrafo.length && lista && bruta.startsWith(" ")) {
      lista.lastElementChild.append(" ", ...trechos(linha));
      continue;
    }
    lista = null;
    paragrafo.push(linha);
  }
  fecharParagrafo();
  return saida;
}

function elemento(tag, texto) {
  const el = document.createElement(tag);
  el.append(...trechos(texto));
  return el;
}

/* "**negrito**" em <strong>; o resto como texto puro (nunca HTML). */
function trechos(texto) {
  const partes = texto.replace(/\[([^\]]+)\]\([^)]*\)/g, "$1").replace(/`/g, "").split("**");
  return partes.flatMap((parte, i) => {
    if (i % 2 === 0) return parte ? [parte] : [];
    if (i === partes.length - 1) return ["**" + parte];
    const forte = document.createElement("strong");
    forte.textContent = parte;
    return [forte];
  });
}

function link(href, texto) {
  const a = document.createElement("a");
  a.href = href;
  a.textContent = texto;
  return a;
}

/* "v0.0.71" em [0, 0, 71]; null para o que não for uma versão. */
function numeros(tag) {
  const m = /^v?(\d+)\.(\d+)\.(\d+)$/i.exec((tag || "").trim());
  return m ? m.slice(1).map(Number) : null;
}

function comparar(a, b) {
  for (let i = 0; i < 3; i++) if (a[i] !== b[i]) return a[i] - b[i];
  return 0;
}

function data(iso) {
  return new Date(iso).toLocaleDateString(english ? "en-US" : "pt-BR", { day: "numeric", month: "long", year: "numeric" });
}
