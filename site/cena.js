/* O laboratório em 3D de "Menos voltas pela sala". A rolagem manda: t vai de
   0 (a abertura) a 6 (a última linha de antes/depois) e tudo na cena é função
   de t, por isso andar para trás desfaz a aula do mesmo jeito.
   0 as máquinas ligam · 1 a mesa do professor · 2 telas bloqueadas ·
   3 arquivos indo · 4 arquivos voltando · 5 o mesmo site · 6 tudo desligado */
import * as T from "./vendor/three.min.js";

const lim = (x, a = 0, b = 1) => Math.min(b, Math.max(a, x));
const suave = (x) => { x = lim(x); return x * x * (3 - 2 * x); };
const entre = (t, a, b) => suave((t - a) / (b - a));
const mix = (a, b, k) => a + (b - a) * k;

/* Câmera em volta do alvo: giro e altura em graus, distância, alvo. O giro
   segue sempre para o mesmo lado, dando a volta na sala. */
const CAMERA = [
  [28, 31, 38, [0, .2, -1]],
  [186, 15, 8.2, [0, 2.3, -7]],
  [336, 31, 28, [0, .6, 0]],
  [300, 28, 33, [0, .8, -1.5]],
  [410, 26, 32, [0, .8, -1.5]],
  [377, 15, 14, [.6, 1.3, 1.6]],
  [396, 34, 39, [0, .2, -1]],
];
const CORES = ["#ffc83d", "#2dd4bf", "#5caeff", "#ffc83d", "#b5a1ff", "#3ddc97", "#0b1b33"];

/* As telas dos alunos, desenhadas uma vez cada */
function tela(pintar, w = 320, h = 200) {
  const c = document.createElement("canvas");
  c.width = w; c.height = h;
  pintar(c.getContext("2d"), w, h);
  const t = new T.CanvasTexture(c);
  t.colorSpace = T.SRGBColorSpace;
  t.anisotropy = 4;
  return t;
}
const r = (g, cor, x, y, w, h) => { g.fillStyle = cor; g.fillRect(x, y, w, h); };
const bola = (g, cor, x, y, raio) => { g.fillStyle = cor; g.beginPath(); g.arc(x, y, raio, 0, 7); g.fill(); };
const DESENHOS = {
  doc(g) {
    r(g, "#4d7fd6", 0, 0, 320, 200); r(g, "#fff", 80, 16, 160, 184); r(g, "#22314d", 100, 36, 84, 12);
    for (let i = 0; i < 7; i++) r(g, "#a9b6ca", 100, 62 + i * 18, i % 3 === 2 ? 70 : 118, 7);
  },
  tabela(g) {
    r(g, "#2e9c8d", 0, 0, 320, 200); r(g, "#fff", 14, 12, 292, 176); r(g, "#1e7b45", 14, 12, 292, 24);
    for (let i = 0; i < 6; i++) r(g, "#d5dee8", 14, 58 + i * 22, 292, 2);
    for (let i = 0; i < 4; i++) r(g, "#d5dee8", 62 + i * 48, 36, 2, 152);
    [40, 64, 88, 116].forEach((a, i) => r(g, "#2fa866", 196 + i * 26, 180 - a, 18, a));
  },
  espaco(g) {
    r(g, "#0e1533", 0, 0, 320, 200); bola(g, "#ffc53d", 70, 90, 38); bola(g, "#c9d4e6", 150, 90, 10);
    bola(g, "#4da3ff", 200, 70, 17); bola(g, "#ff7a66", 262, 112, 14); r(g, "#fff", 30, 160, 130, 12);
  },
  jogo(g) {
    r(g, "#7cc4ff", 0, 0, 320, 200); bola(g, "#ffd23d", 268, 40, 20); r(g, "#fff", 50, 50, 60, 16); r(g, "#fff", 170, 66, 54, 14);
    r(g, "#4fb84a", 0, 150, 320, 50); r(g, "#8a5a32", 180, 126, 26, 24); r(g, "#8a5a32", 246, 112, 26, 38); r(g, "#f2503f", 96, 122, 28, 28);
  },
  slide(g) {
    r(g, "#e8edf5", 0, 0, 320, 200); r(g, "#2f8f3a", 70, 14, 236, 36); r(g, "#fff", 70, 50, 236, 136); r(g, "#fff", 86, 26, 90, 12);
    for (let i = 0; i < 3; i++) { r(g, "#2f8f3a", 14, 14 + i * 46, 44, 34); r(g, "#a9b6ca", 90, 74 + i * 24, 96, 8); }
    ["#4da3ff", "#f2503f", "#ffc53d"].forEach((c, i) => r(g, c, 206 + i * 30, 126, 22, 40));
  },
  trava(g) {
    r(g, "#0a111e", 0, 0, 320, 200);
    g.strokeStyle = "#fff"; g.lineWidth = 13; g.beginPath(); g.arc(160, 82, 25, Math.PI, 0); g.lineTo(185, 104); g.moveTo(135, 82); g.lineTo(135, 104); g.stroke();
    g.fillStyle = "#fff"; g.beginPath(); g.roundRect(116, 98, 88, 66, 12); g.fill(); bola(g, "#0a111e", 160, 131, 9);
  },
  site(g) {
    r(g, "#fff", 0, 0, 320, 200); r(g, "#dce6f5", 0, 0, 320, 26); bola(g, "#f2503f", 16, 13, 5); bola(g, "#ffc53d", 32, 13, 5); r(g, "#fff", 56, 6, 200, 14);
    r(g, "#0c7c74", 0, 26, 320, 78); r(g, "#fff", 26, 46, 124, 15); r(g, "#fff", 26, 72, 80, 9); bola(g, "#ffc53d", 258, 65, 22);
    for (let i = 0; i < 3; i++) r(g, "#bfefe7", 26 + i * 94, 122, 80, 56);
  },
};
const ATIVIDADES = ["doc", "tabela", "espaco", "jogo", "slide", "doc", "tabela", "espaco", "doc", "slide", "jogo", "doc"];

export function criarCena(canvas) {
  const fino = matchMedia("(pointer: fine)").matches;
  const gl = new T.WebGLRenderer({ canvas, antialias: true, alpha: true, powerPreference: "high-performance" });
  gl.setPixelRatio(Math.min(devicePixelRatio, fino ? 1.75 : 1.5));
  gl.shadowMap.enabled = true;
  gl.shadowMap.type = T.PCFShadowMap;
  const cena = new T.Scene();
  const cam = new T.PerspectiveCamera(32, 1, .5, 90);

  const ceu = new T.HemisphereLight("#ffffff", "#7f9fb5", 1.55);
  const sol = new T.DirectionalLight("#fff1d8", 2);
  sol.position.set(9, 17, 8);
  sol.castShadow = true;
  sol.shadow.mapSize.setScalar(fino ? 2048 : 1024);
  Object.assign(sol.shadow.camera, { left: -13, right: 13, top: 13, bottom: -13, near: 2, far: 42 });
  sol.shadow.bias = -.0006;
  sol.shadow.normalBias = .03;
  const brilho = new T.PointLight("#7fd8ff", 0, 22, 1.4);
  brilho.position.set(0, 4.5, 3);
  cena.add(ceu, sol, brilho);

  const mat = (cor, rough = .75) => new T.MeshStandardMaterial({ color: cor, roughness: rough });
  const caixa = (w, h, d, raio = .08) => new T.RoundedBoxGeometry(w, h, d, 3, Math.min(raio, w / 2.01, h / 2.01, d / 2.01));
  const M = { branco: mat("#f7fbfb"), madeira: mat("#f1c98f"), tinta: mat("#16294a", .5), escuro: mat("#0b1b33", .45), cadeira: mat("#ff7a66"), piso: mat("#cfe6e4"), lado: mat("#0f9b8b"), pasta: mat("#ffc83d", .6), papel: mat("#ffffff"), quadro: mat("#ffffff", .4) };
  const por = (geo, m, x, y, z, pai = cena, sombra = true) => {
    const o = new T.Mesh(geo, m);
    o.position.set(x, y, z);
    o.castShadow = sombra;
    o.receiveShadow = true;
    pai.add(o);
    return o;
  };

  /* A sala: piso em duas camadas, quadro na frente */
  por(caixa(19, .5, 21, .24), M.piso, 0, -.26, -1, cena, false);
  por(caixa(19.6, .6, 21.6, .28), M.lado, 0, -.7, -1, cena, false);
  const quadro = new T.Group();
  cena.add(quadro);
  por(caixa(8.4, 3.6, .22, .1), M.tinta, 0, 3.1, -10.9, quadro);
  const lousa = tela((g, w, h) => {
    r(g, "#fff", 0, 0, w, h);
    const l = w / 8.2;
    [..."MIDVIEW"].forEach((c, i) => {
      const x = l * .62 + i * l, y = h * .3;
      g.fillStyle = i === 3 ? "#d94c37" : "#b4ced3"; g.beginPath(); g.roundRect(x, y, l * .9, l * .98, 14); g.fill();
      g.fillStyle = i === 3 ? "#ff8d7b" : "#f4fbfa"; g.beginPath(); g.roundRect(x + 6, y + 4, l * .9 - 12, l * .8, 10); g.fill();
      g.fillStyle = "#0b1b33"; g.font = `900 ${l * .6}px Rubik, sans-serif`; g.textAlign = "center"; g.textBaseline = "middle"; g.fillText(c, x + l * .45, y + l * .45);
    });
  }, 1024, 420);
  const face = por(new T.PlaneGeometry(8, 3.25), new T.MeshStandardMaterial({ map: lousa, roughness: .5 }), 0, 3.1, -10.77, quadro, false);
  face.receiveShadow = true;

  /* As 12 máquinas dos alunos: cada peça é uma malha só, repetida */
  const lugares = [];
  for (let f = 0; f < 3; f++) for (let c = 0; c < 4; c++) lugares.push([(c - 1.5) * 4.1, -1.6 + f * 3.7]);
  const m4 = new T.Matrix4();
  const repetir = (geo, m, x, y, z, girar = 0) => {
    const malha = new T.InstancedMesh(geo, m, lugares.length);
    const giro = new T.Quaternion().setFromEuler(new T.Euler(girar, 0, 0));
    lugares.forEach(([lx, lz], i) => malha.setMatrixAt(i, m4.compose(new T.Vector3(lx + x, y, lz + z), giro, new T.Vector3(1, 1, 1))));
    malha.castShadow = malha.receiveShadow = true;
    malha.frustumCulled = false;
    cena.add(malha);
  };
  repetir(caixa(3.1, .16, 1.55, .07), M.madeira, 0, 1.28, 0);
  for (const x of [-1.38, 1.38]) repetir(caixa(.13, 1.25, 1.3, .05), M.branco, x, .6, 0);
  repetir(caixa(2.02, 1.32, .14, .09), M.tinta, 0, 2.36, -.32);
  repetir(caixa(.24, .5, .1, .04), M.escuro, 0, 1.6, -.38);
  repetir(caixa(.8, .06, .46, .03), M.escuro, 0, 1.4, -.34);
  repetir(caixa(1.14, .07, .36, .03), M.branco, -.1, 1.4, .36);
  repetir(caixa(.17, .08, .26, .035), M.branco, .74, 1.4, .36);
  repetir(caixa(.95, .14, .9, .06), M.cadeira, 0, .82, 1.5);
  repetir(caixa(.95, .95, .13, .06), M.cadeira, 0, 1.45, 1.95, .1);
  repetir(new T.CylinderGeometry(.06, .06, .7, 10), M.escuro, 0, .4, 1.5);
  repetir(new T.CylinderGeometry(.4, .46, .07, 20), M.escuro, 0, .05, 1.5);

  /* Uma tela mistura três imagens (atividade, cadeado, site) que descem como
     uma cortina, e o quanto está ligada */
  const tex = Object.fromEntries(Object.entries(DESENHOS).map(([n, d]) => [n, tela(d)]));
  const vidro = (a) => new T.ShaderMaterial({
    uniforms: { a: { value: a }, b: { value: tex.trava }, c: { value: tex.site }, trava: { value: 0 }, site: { value: 0 }, on: { value: 0 } },
    vertexShader: "varying vec2 u; void main(){ u = uv; gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.); }",
    fragmentShader: `varying vec2 u; uniform sampler2D a, b, c; uniform float trava, site, on;
      void main(){
        vec3 k = texture2D(a, u).rgb;
        k = mix(k, texture2D(c, u).rgb, step(1. - site, u.y));
        k = mix(k, texture2D(b, u).rgb, step(1. - trava, u.y));
        float faixa = step(abs(u.y - .5), on * .5) * step(.001, on);
        k = mix(vec3(.012, .022, .045), k + (1. - on) * .7, faixa);
        gl_FragColor = vec4(k, 1.);
        #include <colorspace_fragment>
      }`,
  });
  const placa = new T.PlaneGeometry(1.84, 1.15);
  const telas = lugares.map(([x, z], i) => {
    const o = new T.Mesh(placa, vidro(tex[ATIVIDADES[i]]));
    o.position.set(x, 2.37, z - .245);
    cena.add(o);
    return o.material.uniforms;
  });

  /* A mesa do professor, de frente para a turma: na tela, as mesmas 12 telas */
  const mesa = new T.Group();
  mesa.position.set(0, 0, -7);
  cena.add(mesa);
  por(caixa(5.4, .2, 2, .08), M.madeira, 0, 1.36, 0, mesa);
  for (const x of [-2.45, 2.45]) por(caixa(.16, 1.3, 1.7, .06), M.branco, x, .64, 0, mesa);
  por(caixa(4.8, .9, .1, .04), M.lado, 0, .85, .8, mesa);
  por(caixa(3.4, 2.05, .16, .1), M.tinta, 0, 2.9, .25, mesa);
  por(caixa(.34, .6, .12, .05), M.escuro, 0, 1.75, .3, mesa);
  por(caixa(1.2, .07, .6, .03), M.escuro, 0, 1.49, .25, mesa);
  por(caixa(1.5, .08, .44, .03), M.branco, 0, 1.5, -.55, mesa);
  por(caixa(.22, .09, .32, .04), M.cadeira, 1.1, 1.5, -.55, mesa);
  const fundoProf = por(new T.PlaneGeometry(3.2, 1.86), new T.MeshBasicMaterial({ color: "#0a111e" }), 0, 2.9, .165, mesa, false);
  fundoProf.rotation.y = Math.PI;
  const mini = new T.PlaneGeometry(.7, .44);
  lugares.forEach((_, i) => {
    const o = new T.Mesh(mini, vidro(tex[ATIVIDADES[i]]));
    o.material.uniforms = telas[i];
    o.rotation.y = Math.PI;
    o.position.set(1.14 - (i % 4) * .76, 3.44 - Math.floor(i / 4) * .54, .155);
    mesa.add(o);
  });

  /* Os arquivos: uma pasta para cada aluno, que sai da mesa e volta */
  const gPasta = caixa(.86, .62, .07, .04), gAba = caixa(.36, .14, .07, .03), gFolha = caixa(.74, .56, .03, .01);
  const pastas = lugares.map((l, i) => {
    const g = new T.Group();
    por(gFolha, M.papel, 0, .1, .03, g);
    por(gPasta, M.pasta, 0, 0, 0, g);
    por(gAba, M.pasta, -.22, .35, 0, g);
    cena.add(g);
    return { g, casa: new T.Vector3(-1.9 + (i % 4) * .1, 1.55 + i * .085, -6.9), fim: new T.Vector3(l[0] + .75, 3.45, l[1] - .1) };
  });

  const corA = new T.Color(), corB = new T.Color();
  const palco = canvas.parentElement;
  let largo = true;

  function medir() {
    const w = canvas.clientWidth, h = canvas.clientHeight;
    if (!w || !h) return;
    largo = palco.clientWidth > 900 || palco.clientWidth / palco.clientHeight >= 1.5;
    gl.setSize(w, h, false);
    cam.aspect = w / h;
    /* O texto fica à esquerda (ou embaixo, no celular): a cena vai para o
       lado que sobra. */
    if (largo) cam.setViewOffset(w, h, -w * .17, 0, w, h);
    else cam.setViewOffset(w, h, 0, h * .17, w, h);
    cam.updateProjectionMatrix();
  }

  function desenhar(t, mx = 0, my = 0) {
    t = lim(t, 0, 6);
    const k = Math.min(5, Math.floor(t)), e = suave((t - k - .18) / .64);
    const A = CAMERA[k], B = CAMERA[k + 1];
    const giro = (mix(A[0], B[0], e) + mx * 5) * Math.PI / 180;
    const alto = lim(mix(A[1], B[1], e) + Math.sin(e * Math.PI) * 7 - my * 3, 6, 70) * Math.PI / 180;
    const longe = (mix(A[2], B[2], e) + Math.sin(e * Math.PI) * 5) * (largo ? 1 : lim(1.28 / cam.aspect, 1, 2) * .86);
    const alvo = A[3].map((v, i) => mix(v, B[3][i], e));
    cam.position.set(alvo[0] + Math.sin(giro) * Math.cos(alto) * longe, alvo[1] + Math.sin(alto) * longe, alvo[2] + Math.cos(giro) * Math.cos(alto) * longe);
    cam.lookAt(alvo[0], alvo[1], alvo[2]);

    /* Do lado do professor, o quadro desce para a câmera passar */
    const atras = suave((-Math.cos(giro) - .1) / .5);
    quadro.position.y = -5.6 * atras;
    quadro.visible = atras < .99;

    const noite = entre(t, 5.45, 5.95);
    palco.style.backgroundColor = `#${corA.set(CORES[k]).lerp(corB.set(CORES[k + 1]), e).getHexString()}`;
    ceu.intensity = mix(1.55, .42, noite);
    sol.intensity = mix(2, .22, noite);
    let acesas = 0;
    telas.forEach((u, i) => {
      const n = i / 12;
      u.on.value = entre(t, .06 + n * .34, .16 + n * .34) * (1 - entre(t, 5.5 + n * .34, 5.58 + n * .34));
      u.trava.value = entre(t, 1.62 + n * .24, 1.72 + n * .24) * (1 - entre(t, 2.45 + n * .1, 2.55 + n * .1));
      u.site.value = entre(t, 4.62 + n * .22, 4.74 + n * .22);
      acesas += u.on.value;
    });
    brilho.intensity = noite * acesas * 3;

    pastas.forEach(({ g, casa, fim }, i) => {
      const n = i / 12;
      const vai = entre(t, 2.62 + n * .3, 2.86 + n * .3), volta = entre(t, 3.62 + n * .3, 3.86 + n * .3);
      const onde = vai * (1 - volta), voando = Math.sin(onde * Math.PI);
      const existe = entre(t, 2.4, 2.55) * (1 - entre(t, 4.3, 4.45));
      g.visible = existe > .01;
      if (!g.visible) return;
      g.position.lerpVectors(casa, fim, onde);
      g.position.y += voando * 3.6;
      g.rotation.set(mix(-Math.PI / 2, 0, onde), onde * Math.PI * 2 * (volta ? -1 : 1), voando * .5);
      g.scale.setScalar(existe * mix(1, 1.35, onde));
    });
    gl.render(cena, cam);
  }

  medir();
  return { medir, desenhar };
}
