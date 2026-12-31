const english = document.documentElement.lang.startsWith("en");

iniciarMenu();
iniciarTeclas();
window.Sala = iniciarSala();
iniciarVideo();
iniciarFuncoes();

/* No celular, o menu abre pelo botão e fecha ao escolher uma seção. No
   computador, a seção que está na tela fica marcada. */
function iniciarMenu() {
  const nav = document.getElementById("nav");
  const botao = document.querySelector(".menu");
  const abrir = (aberto) => {
    nav.classList.toggle("open", aberto);
    botao.setAttribute("aria-expanded", String(aberto));
  };
  botao.addEventListener("click", () => abrir(!nav.classList.contains("open")));
  nav.addEventListener("click", (e) => { if (e.target.closest("a")) abrir(false); });
  document.addEventListener("keydown", (e) => {
    if (e.key !== "Escape" || !nav.classList.contains("open")) return;
    abrir(false);
    botao.focus();
  });

  if (!("IntersectionObserver" in window)) return;
  const links = [...nav.querySelectorAll('a[href^="#"]')];
  const olho = new IntersectionObserver((vistos) => {
    vistos.forEach((v) => {
      const a = links.find((l) => l.hash === `#${v.target.id}`);
      if (a) a.classList.toggle("here", v.isIntersecting);
    });
  }, { rootMargin: "-45% 0px -54% 0px" });
  links.forEach((a) => {
    const alvo = document.querySelector(a.hash);
    if (alvo) olho.observe(alvo);
  });
}

/* As teclas do nome descem quando a mesma letra é apertada no teclado. */
function iniciarTeclas() {
  const mover = (e, baixo) => {
    if (e.key.length !== 1) return;
    document.querySelectorAll(`.key[data-key="${CSS.escape(e.key.toLowerCase())}"]`)
      .forEach((t) => t.classList.toggle("down", baixo));
  };
  document.addEventListener("keydown", (e) => { if (!e.ctrlKey && !e.metaKey && !e.altKey) mover(e, true); });
  document.addEventListener("keyup", (e) => mover(e, false));
  window.addEventListener("blur", () => document.querySelectorAll(".key.down").forEach((t) => t.classList.remove("down")));
}

/* A sala de aula do alto: os botões agem nas 12 telas fictícias, e um clique
   numa tela mostra ela grande, como no programa. */
function iniciarSala() {
  const sala = document.getElementById("lab");
  const aviso = document.getElementById("lab-status");
  const ligadas = document.getElementById("lab-on");
  const vista = sala.querySelector(".lab-view");
  const grande = sala.querySelector(".lab-big");
  const botao = (nome) => document.querySelector(`[data-act="${nome}"]`);
  const frases = english ? {
    lock: "All 12 screens locked. Eyes on you.", unlock: "Screens unlocked.",
    msg: "Message sent to the whole class.", site: "Same website open on 12 machines.",
    off: "Lab shut down.", on: "Lab turned on over the network.",
    turnOff: "Shut down", turnOn: "Turn on", lockB: "Lock screens", unlockB: "Unlock screens",
    count: (n) => `${n} of 12 on`, view: (n) => `Viewing the screen of ALUNO-${n}.`, dead: (n) => `ALUNO-${n} is off.`,
  } : {
    lock: "As 12 telas bloqueadas. Atenção em você.", unlock: "Telas desbloqueadas.",
    msg: "Mensagem na tela da turma toda.", site: "O mesmo site aberto em 12 máquinas.",
    off: "Laboratório desligado.", on: "Laboratório ligado pela rede.",
    turnOff: "Desligar", turnOn: "Ligar", lockB: "Bloquear telas", unlockB: "Desbloquear telas",
    count: (n) => `${n} de 12 ligadas`, view: (n) => `Vendo a tela do ALUNO-${n}.`, dead: (n) => `ALUNO-${n} está desligado.`,
  };
  const tem = (c) => sala.classList.contains(c);
  let espera = 0;
  let origem = null;

  function por(classe, liga) {
    sala.classList.toggle(classe, liga);
    if (classe === "is-locked") {
      const b = botao("lock");
      b.classList.toggle("on", liga);
      b.setAttribute("aria-pressed", String(liga));
      b.querySelector("span").textContent = liga ? frases.unlockB : frases.lockB;
    }
    if (classe === "is-off") {
      botao("off").querySelector("span").textContent = liga ? frases.turnOn : frases.turnOff;
      ligadas.textContent = frases.count(liga ? 0 : 12);
    }
  }
  function fecharVista() {
    if (vista.hidden) return;
    vista.hidden = true;
    grande.replaceChildren();
    if (origem) origem.focus({ preventScroll: true });
    origem = null;
  }
  function abrirVista(pc) {
    grande.replaceChildren(pc.querySelector(".scr").cloneNode(true));
    vista.hidden = false;
    aviso.textContent = frases.view(pc.dataset.n);
  }

  const acoes = {
    lock() {
      const liga = !tem("is-locked");
      por("is-locked", liga);
      return liga ? frases.lock : frases.unlock;
    },
    msg() {
      por("is-locked", false);
      por("is-msg", true);
      espera = setTimeout(() => por("is-msg", false), 4500);
      return frases.msg;
    },
    site() {
      por("is-locked", false);
      por("is-site", true);
      return frases.site;
    },
    off() {
      const desliga = !tem("is-off");
      if (desliga) ["is-locked", "is-site"].forEach((c) => por(c, false));
      por("is-off", desliga);
      return desliga ? frases.off : frases.on;
    },
  };
  function agir(nome) {
    clearTimeout(espera);
    por("is-msg", false);
    if (nome !== "off") por("is-off", false);
    else if (!vista.hidden) { origem = null; fecharVista(); }
    aviso.textContent = acoes[nome]();
  }
  document.querySelectorAll("[data-act]").forEach((b) => b.addEventListener("click", () => agir(b.dataset.act)));

  sala.querySelectorAll(".pc").forEach((pc) => pc.addEventListener("click", () => {
    if (tem("is-off")) {
      aviso.textContent = frases.dead(pc.dataset.n);
      return;
    }
    origem = pc;
    abrirVista(pc);
    vista.querySelector(".lab-back").focus({ preventScroll: true });
  }));
  vista.querySelector(".lab-back").addEventListener("click", fecharVista);
  vista.addEventListener("keydown", (e) => { if (e.key === "Escape") fecharVista(); });

  /* Para a demonstração automática (motion.js): as mesmas ações, sem mexer
     no foco nem falar com o leitor de tela. */
  return { sala, aviso, agir, abrirVista, fecharVista, ligar: (sim) => por("is-off", !sim) };
}

function iniciarVideo() {
  const video = document.querySelector(".frame video");
  const botao = document.querySelector(".bigplay");
  video.controls = false;
  botao.addEventListener("click", () => {
    video.controls = true;
    video.play().catch(() => {});
    video.focus({ preventScroll: true });
  });
  video.addEventListener("play", () => { botao.hidden = true; });
}

/* Os grupos de funções: um por vez, escolhido nos botões ou pelo endereço
   (#energia, #tela...). Sem JavaScript, aparecem todos, um embaixo do outro. */
function iniciarFuncoes() {
  const abas = [...document.querySelectorAll(".tab")];
  const mostrar = (id) => {
    if (!abas.some((a) => a.hash === `#${id}`)) return false;
    abas.forEach((a) => {
      const ativa = a.hash === `#${id}`;
      a.classList.toggle("on", ativa);
      if (ativa) a.setAttribute("aria-current", "true");
      else a.removeAttribute("aria-current");
      document.querySelector(a.hash).classList.toggle("on", ativa);
    });
    return true;
  };
  abas.forEach((a) => a.addEventListener("click", (e) => {
    e.preventDefault();
    mostrar(a.hash.slice(1));
    history.replaceState(null, "", a.hash);
  }));
  const peloEndereco = () => {
    const id = location.hash.slice(1);
    if (mostrar(id)) document.getElementById(id).scrollIntoView();
  };
  mostrar("energia");
  peloEndereco();
  window.addEventListener("hashchange", peloEndereco);
}

/* As versões publicadas no GitHub: quantas vezes o instalador foi baixado
   (somando todas), a versão mais nova ao lado dos botões de baixar e, em
   #novidades-lista, o que as últimas trouxeram. Sem resposta da API, as
   linhas continuam escondidas e as novidades ficam só com o link. As frases
   seguem a língua da página (lang do <html>). */
const RELEASES = "https://github.com/ArnoNeto1/midview/releases";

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
  if (window.contarNumero) window.contarNumero(item.querySelector("span"));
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
