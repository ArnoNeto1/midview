/* O movimento da página: a abertura, as teclas que caem, a demonstração da
   sala, a cena 3D guiada pela rolagem e tudo que entra ao rolar. Só roda se
   a pessoa não pediu menos movimento no sistema; sem este arquivo, a página
   aparece inteira e parada. */
(() => {
  const raiz = document.documentElement;
  if (!raiz.classList.contains("anima")) return;

  const todos = (s, e = document) => [...e.querySelectorAll(s)];
  const um = (s, e = document) => e.querySelector(s);
  const lim = (x, a = 0, b = 1) => Math.min(b, Math.max(a, x));
  const dormir = (ms) => new Promise((ok) => setTimeout(ok, ms));
  const abrindo = raiz.classList.contains("abrindo");
  const ENTRADA = abrindo ? 950 : 100;
  raiz.style.setProperty("--entrada", `${ENTRADA}ms`);
  const hero = um(".hero");
  const historia = um(".historia");
  let parado = false;

  /* ---------- Títulos: as palavras sobem de trás de uma linha ---------- */
  function palavras(el) {
    let n = 0;
    const andar = (no) => [...no.childNodes].forEach((f) => {
      if (f.nodeType !== 3) { andar(f); return; }
      f.replaceWith(...f.textContent.split(/(\s+)/).filter(Boolean).map((p) => {
        if (!p.trim()) return document.createTextNode(" ");
        const fora = document.createElement("span");
        const dentro = document.createElement("span");
        fora.className = "pal";
        dentro.textContent = p;
        dentro.style.setProperty("--n", n++);
        fora.append(dentro);
        return fora;
      }));
    });
    andar(el);
  }
  const titulos = todos("main h1, main h2, .panel h3");
  titulos.forEach(palavras);

  /* ---------- Entradas por tempo: quando o elemento aparece ---------- */
  const marcar = (sel, tipo) => todos(sel).forEach((el, i) => {
    el.dataset.m = tipo;
    el.style.setProperty("--n", i);
  });
  marcar(".facts li", "pula");
  marcar(".tab", "pula");
  marcar(".releases", "dir");
  marcar(".head > p", "sobe");
  marcar(".steps li", "sobe");
  marcar(".end .wrap > :not(h2)", "sobe");
  todos(".head > p").forEach((el) => el.style.setProperty("--n", 3));
  const olho = new IntersectionObserver((vistos) => vistos.forEach((v) => {
    if (!v.isIntersecting) return;
    olho.unobserve(v.target);
    v.target.classList.add("viu");
    const tecla = v.target.matches(".steps li") && um(".key", v.target);
    if (tecla) apertar(tecla, 900 + 260 * [...v.target.parentNode.children].indexOf(v.target));
  }), { rootMargin: "0px 0px -10% 0px" });
  [...titulos, ...todos("[data-m]")].forEach((el) => {
    if (el.tagName !== "H1") olho.observe(el);
  });
  setTimeout(() => um("h1").classList.add("viu"), ENTRADA + 250);

  async function apertar(tecla, espera = 0, tempo = 190) {
    await dormir(espera);
    tecla.classList.add("down");
    await dormir(tempo);
    tecla.classList.remove("down");
  }
  const digitar = (teclas, passo = 95) => teclas.forEach((t, i) => apertar(t, i * passo));

  window.contarNumero = (el) => {
    const texto = el.textContent;
    const achado = /[\d.,]*\d/.exec(texto);
    const fim = achado && Number(achado[0].replace(/\D/g, ""));
    if (!fim) return;
    const lingua = raiz.lang;
    const inicio = performance.now() + ENTRADA + 500;
    const passo = (agora) => {
      const k = lim((agora - inicio) / 1500);
      el.textContent = k < 1 ? texto.replace(achado[0], Math.round(fim * (1 - (1 - k) ** 3)).toLocaleString(lingua)) : texto;
      if (k < 1) requestAnimationFrame(passo);
    };
    requestAnimationFrame(passo);
  };

  /* ---------- Entradas presas à rolagem: --p vai de 0 a 1 ---------- */
  const presos = [];
  const prender = (sel, tipos, passo = .07) => todos(sel).forEach((el, i) => {
    el.dataset.p = tipos[i % tipos.length];
    presos.push({ el, atraso: (i % tipos.length) * passo, p: -1 });
  });
  prender(".frame", ["tela"]);
  prender(".under > *", ["esq", "dir"], 0);
  prender(".panels", ["sobe"]);
  prender(".devices .tablet, .devices .phone", ["tablet", "fone"], .12);
  prender(".cards .card", ["esq", "sobe", "dir"]);
  prender(".wall > *", ["esq", "dir"], 0);
  prender(".extras > *", ["esq", "sobe", "esq", "dir"]);
  prender(".rules", ["esq", "dir"], 0);
  prender(".keys.low .key", ["tecla", "tecla", "tecla", "tecla", "tecla", "tecla", "tecla"], .055);

  const topoDe = (el) => {
    let y = 0;
    for (let e = el; e; e = e.offsetParent) y += e.offsetTop;
    return y;
  };
  const fim = um(".end");
  const botaoFim = um(".end .btn");
  const seta = um(".end .seta");
  const paineis = um(".panels");
  const objetos = todos(".obj").map((el) => ({ el, d: Number(el.dataset.d), y: 0 }));
  const M = { H: 1, max: 1 };
  function medir() {
    M.H = window.innerHeight;
    M.max = Math.max(1, raiz.scrollHeight - M.H);
    presos.forEach((o) => {
      const y = topoDe(o.el);
      if (o.el.dataset.p === "tecla") {
        o.b = M.max - M.H * (.06 + .33 - o.atraso);
        o.a = o.b - M.H * .26;
        return;
      }
      o.a = y - M.H * (1 - o.atraso);
      o.b = Math.min(y - M.H * (.6 - o.atraso), M.max - 4);
      o.a = Math.min(o.a, o.b - M.H * .2);
    });
    objetos.forEach((o) => { o.y = topoDe(o.el) + o.el.offsetHeight / 2; });
    M.hero = hero.offsetHeight;
    M.paineis = topoDe(paineis);
    M.paineisH = paineis.offsetHeight;
    M.fim = topoDe(fim);
    M.botao = topoDe(botaoFim);
    M.botaoX = botaoFim.getBoundingClientRect().left + botaoFim.offsetWidth * .78;
    M.historia = topoDe(historia);
    M.historiaH = historia.offsetHeight;
    pedir();
  }

  /* ---------- Um quadro só para tudo que depende da rolagem e do mouse ---------- */
  const progresso = um(".progresso");
  const correndo = todos(".corre");
  let pedido = 0, ultimoY = window.scrollY, antes = 0, vel = 0;
  let mx = 0, my = 0, alvoX = 0, alvoY = 0, clicou = false;
  function pedir() { if (!pedido) pedido = requestAnimationFrame(quadro); }
  function quadro(agora) {
    pedido = 0;
    const y = window.scrollY, H = M.H;
    const dt = lim(agora - antes, 8, 60);
    antes = agora;
    vel += (lim((y - ultimoY) / dt, -4, 4) - vel) * .2;
    ultimoY = y;
    mx += (alvoX - mx) * .1;
    my += (alvoY - my) * .1;

    progresso.style.scale = `${y / M.max} 1`;
    presos.forEach((o) => {
      const x = lim((y - o.a) / (o.b - o.a));
      const p = 1 - (1 - x) ** 3;
      if (Math.abs(p - o.p) < .0005) return;
      o.p = p;
      o.el.style.setProperty("--p", p.toFixed(4));
    });
    if (y < M.hero) {
      hero.style.setProperty("--sai", (y / M.hero).toFixed(4));
      hero.style.setProperty("--mx", mx.toFixed(3));
      hero.style.setProperty("--my", my.toFixed(3));
    }
    objetos.forEach((o) => {
      const longe = (o.y - y - H / 2) / H;
      if (longe > -1.2 && longe < 1.2) o.el.style.transform = `translate(${(mx * 26 * o.d).toFixed(1)}px, ${(longe * 90 * o.d * (o.y < H ? .4 : 1) + my * 18 * o.d).toFixed(1)}px) rotate(${(longe * 26 * o.d).toFixed(1)}deg)`;
    });
    if (y + H > M.paineis && y < M.paineis + M.paineisH) paineis.style.setProperty("--k", lim((M.paineis + H * .45 - y - H / 2) / H, -1, 1).toFixed(4));
    if (y + H > M.fim) voarSeta(y, H);
    if (Math.abs(vel) > .01) correndo.forEach((c) => c.getAnimations().forEach((a) => { a.playbackRate = 1 + Math.min(Math.abs(vel) * 3, 7); }));
    if (cena3d) cena3d(y, H);

    if (Math.abs(vel) > .01 || Math.abs(alvoX - mx) > .004 || Math.abs(alvoY - my) > .004) pedir();
  }

  /* A seta do mouse vem voando e aperta "Baixar o instalador" */
  function voarSeta(y, H) {
    const chegar = Math.min(M.botao - H * .58, M.max - H * .3);
    const de = Math.min(M.fim - H * .75, chegar - H * .35);
    const k = lim((y - de) / (chegar - de)), s = k * k * (3 - 2 * k), v = 1 - s;
    const w = raiz.clientWidth, by = M.botao - M.fim + botaoFim.offsetHeight * .55;
    const x = v * v * (w + 60) + 2 * v * s * (w * .1) + s * s * M.botaoX;
    const yy = v * v * (by - 260) + 2 * v * s * (by + 330) + s * s * by;
    seta.style.transform = `translate(${x.toFixed(1)}px, ${yy.toFixed(1)}px) rotate(${(v * 70).toFixed(1)}deg) scale(${(1 + v * .9).toFixed(3)})`;
    if (k === 1 && !clicou) {
      clicou = true;
      botaoFim.classList.add("aperta");
      seta.classList.add("clica");
      setTimeout(() => { botaoFim.classList.remove("aperta"); seta.classList.remove("clica"); }, 260);
    } else if (k < .85) clicou = false;
  }

  if (window.matchMedia("(pointer: fine)").matches) window.addEventListener("pointermove", (e) => {
    alvoX = e.clientX / window.innerWidth * 2 - 1;
    alvoY = e.clientY / window.innerHeight * 2 - 1;
    pedir();
  }, { passive: true });
  window.addEventListener("scroll", pedir, { passive: true });

  /* ---------- O laboratório em 3D ---------- */
  let cena3d = null;
  const temWebgl = () => {
    try { return Boolean(document.createElement("canvas").getContext("webgl2")); } catch { return false; }
  };
  if (historia && temWebgl()) prepararHistoria();
  function prepararHistoria() {
    historia.classList.add("tem3d");
    const falas = [um(".head", historia), ...todos(".swap li", historia)];
    const ultimo = falas.length - 1;
    const marcos = document.createElement("div");
    marcos.className = "marcos";
    marcos.setAttribute("aria-hidden", "true");
    marcos.append(...falas.map(() => document.createElement("i")));
    um(".palco3d").append(marcos);
    let cena = null, t = 0, atual = -1, quadro3d = 0, visivel = false;
    const falar = (n) => {
      if (n === atual) return;
      atual = n;
      falas.forEach((f, i) => { f.classList.toggle("on", i === n); f.classList.toggle("foi", i < n); });
      [...marcos.children].forEach((m, i) => { m.classList.toggle("on", i < n); m.classList.toggle("agora", i === n); });
    };
    falar(0);
    const alvo = () => lim((window.scrollY - M.historia) / (M.historiaH - M.H)) * ultimo;
    let ultimo3d = 0;
    const girar = (agora) => {
      const dt = lim(agora - ultimo3d, 4, 100);
      ultimo3d = agora;
      quadro3d = 0;
      if (!cena || !visivel) return;
      const falta = alvo() - t;
      t = Math.abs(falta) < .0008 ? alvo() : t + falta * (1 - Math.exp(-dt / 110));
      cena.desenhar(t, mx, my);
      if (Math.abs(falta) >= .0008) quadro3d = requestAnimationFrame(girar);
    };
    cena3d = (y, H) => {
      visivel = y + H > M.historia - 50 && y < M.historia + M.historiaH + 50;
      if (!visivel) return;
      falar(Math.round(alvo()));
      if (!quadro3d) quadro3d = requestAnimationFrame(girar);
    };
    const desistir = () => {
      cena = null;
      cena3d = null;
      historia.classList.remove("tem3d");
      marcos.remove();
      medir();
    };
    const perto = new IntersectionObserver((v) => {
      if (!v.some((e) => e.isIntersecting)) return;
      perto.disconnect();
      const canvas = um("canvas", historia);
      canvas.addEventListener("webglcontextlost", desistir);
      Promise.all([import("./cena.js"), document.fonts.load("900 40px Rubik")]).then(([m]) => {
        cena = m.criarCena(canvas);
        new ResizeObserver(() => { cena?.medir(); cena?.desenhar(t); }).observe(canvas.parentElement);
        t = alvo();
        cena.desenhar(t);
        canvas.classList.add("pronta");
        pedir();
      }).catch(desistir);
    }, { rootMargin: "150% 0px" });
    perto.observe(historia);
  }

  /* ---------- A demonstração do alto: uma seta usa a sala sozinha ---------- */
  const { sala, aviso, agir, abrirVista, fecharVista, ligar } = window.Sala;
  const area = um(".hero-grid");
  let usou = false, heroVisto = true;
  const mao = document.createElement("span");
  mao.className = "mao";
  mao.setAttribute("aria-hidden", "true");
  mao.append(seta.firstElementChild.cloneNode(true));
  area.append(mao);
  const pausa = um(".pausa");
  pausa.hidden = false;

  const parar = () => {
    if (usou) return;
    usou = true;
    aviso.setAttribute("aria-live", "polite");
    mao.classList.remove("vista");
  };
  [sala, um(".acts")].forEach((e) => {
    e.addEventListener("pointerdown", parar);
    e.addEventListener("keydown", parar);
  });
  pausa.addEventListener("click", () => {
    parado = !parado;
    raiz.classList.toggle("parado", parado);
    pausa.textContent = parado ? pausa.dataset.segue : pausa.dataset.pausa;
  });
  new IntersectionObserver((v) => { heroVisto = v.at(-1).isIntersecting; }, { threshold: .15 }).observe(hero);

  const podeSeguir = async () => {
    while (!usou && (parado || !heroVisto || document.hidden)) await dormir(300);
    return !usou;
  };
  async function irPara(alvo) {
    const a = area.getBoundingClientRect(), r = alvo.getBoundingClientRect();
    mao.style.transform = `translate(${r.left - a.left + r.width * .7}px, ${r.top - a.top + r.height * .55}px)`;
    await dormir(950);
    if (!await podeSeguir()) return false;
    mao.classList.add("clica");
    alvo.classList.add("aperta");
    await dormir(170);
    mao.classList.remove("clica");
    alvo.classList.remove("aperta");
    return !usou;
  }
  async function demonstrar() {
    const acao = (n) => um(`[data-act="${n}"]`);
    const passos = [
      [() => acao("lock"), () => agir("lock"), 2300],
      [() => acao("lock"), () => agir("lock"), 1100],
      [() => acao("msg"), () => agir("msg"), 2600],
      [() => acao("site"), () => agir("site"), 2300],
      [() => um('.pc[data-n="06"]', sala), () => abrirVista(um('.pc[data-n="06"]', sala)), 2200],
      [() => um(".lab-back", sala), fecharVista, 900],
      [() => acao("off"), () => agir("off"), 1900],
      [() => acao("off"), () => agir("off"), 2400],
    ];
    aviso.setAttribute("aria-live", "off");
    await dormir(ENTRADA + 3300);
    if (usou) return;
    mao.classList.add("vista");
    for (let i = 0; ; i = (i + 1) % passos.length) {
      if (!await podeSeguir()) return;
      const [alvo, fazer, espera] = passos[i];
      if (!await irPara(alvo())) return;
      fazer();
      await dormir(espera);
    }
  }

  /* ---------- Abertura ---------- */
  ligar(false);
  setTimeout(() => { if (!usou) ligar(true); }, ENTRADA + 1500);
  demonstrar();
  const teclasTopo = todos(".hero .keys .key");
  setInterval(() => { if (!parado && heroVisto && !document.hidden) digitar(teclasTopo); }, 7000);

  /* O que está fora da tela não gasta processador */
  const fora = new IntersectionObserver((v) => v.forEach((e) => e.target.classList.toggle("fora", !e.isIntersecting)), { rootMargin: "60px" });
  [hero, fim, ...todos(".fitas, .devices, #comecar, #start")].forEach((e) => fora.observe(e));

  /* Quem chega por um link direto (#comecar) fica no lugar certo enquanto a
     cena 3D e as versões do GitHub mudam a altura da página. */
  let destino = location.hash.length > 1 && document.getElementById(location.hash.slice(1));
  const soltar = () => { destino = null; };
  ["wheel", "touchstart", "pointerdown", "keydown"].forEach((e) => window.addEventListener(e, soltar, { once: true, passive: true }));
  setTimeout(soltar, 5000);
  const ajustar = () => {
    if (destino) destino.scrollIntoView({ behavior: "instant" });
    medir();
  };

  ajustar();
  window.addEventListener("load", ajustar);
  new ResizeObserver(ajustar).observe(document.body);
  window.addEventListener("resize", medir);
  document.fonts.ready.then(medir);
})();
