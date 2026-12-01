"use strict";

const editor = document.getElementById("editor");
const preview = document.getElementById("preview");
const splitter = document.getElementById("splitter");
const editorWrap = document.getElementById("editor-wrap");
const host = window.chrome && window.chrome.webview; // 在 MdPreview.exe 裡才有
let localImageUrl = null;

// ---- Markdown 轉換 ----
const md = window.markdownit({
  html: true,
  linkify: true,
  highlight(code, lang) {
    if (lang === "mermaid") {
      return `<pre class="mermaid">${md.utils.escapeHtml(code)}</pre>`;
    }
    if (lang && hljs.getLanguage(lang)) {
      return `<pre><code class="hljs language-${lang}">${hljs.highlight(code, { language: lang, ignoreIllegals: true }).value}</code></pre>`;
    }
    return ""; // 交給 markdown-it 用預設方式輸出
  },
});

// 每個區塊在 HTML 上記下它在原始文字的第幾行（data-line），捲動同步靠這個對位置
md.core.ruler.push("source_line", (state) => {
  for (const t of state.tokens) {
    if (t.map && t.nesting === 1) {
      t.attrSet("data-line", String(t.map[0]));
      t.attrSet("data-line-end", String(t.map[1]));
    }
  }
});
for (const rule of ["fence", "code_block", "hr"]) {
  const original = md.renderer.rules[rule];
  md.renderer.rules[rule] = (tokens, idx, options, env, self) => {
    const html = original ? original(tokens, idx, options, env, self) : self.renderToken(tokens, idx, options);
    const map = tokens[idx].map;
    return map ? html.replace(/^<(\w+)/, `<$1 data-line="${map[0]}" data-line-end="${map[1]}"`) : html;
  };
}

mermaid.initialize({ startOnLoad: false, securityLevel: "strict" });

let renderSeq = 0;
let waitingForLayout = false;
let requestedAnchor = null;
async function render() {
  if (editor.clientWidth === 0) {
    waitingForLayout = true;
    return;
  }
  waitingForLayout = false;
  const seq = ++renderSeq;
  const scrollTop = preview.parentElement.scrollTop;
  preview.innerHTML = md.render(editor.value);

  // 相對路徑的圖片，指到 .md 檔所在的資料夾
  for (const img of localImageUrl ? preview.querySelectorAll("img[src]") : []) {
    const src = img.getAttribute("src");
    if (!/^[a-z][a-z0-9+.-]*:/i.test(src) && !src.startsWith("//")) {
      const hash = src.indexOf("#");
      const path = (hash < 0 ? src : src.slice(0, hash)).replace(/^\//, "");
      const fragment = hash < 0 ? "" : src.slice(hash);
      img.src = localImageUrl + "?src=" + encodeURIComponent(path) + fragment;
    }
  }

  // 標題加上 id，讓目錄裡的 #錨點 連結可以跳過去
  for (const h of preview.querySelectorAll("h1, h2, h3, h4, h5, h6")) {
    h.id = h.textContent.trim().toLowerCase().replace(/\s+/g, "-").replace(/[^\p{L}\p{N}_-]/gu, "");
  }

  const nodes = preview.querySelectorAll("pre.mermaid");
  anchors = null;
  for (const node of nodes) {
    if (seq !== renderSeq) return; // 已經有更新的內容在算，放棄這一輪
    const source = node.textContent;
    try {
      const { svg } = await mermaid.render("mmd-" + seq + "-" + Math.random().toString(36).slice(2), source);
      if (seq !== renderSeq) return;
      node.innerHTML = svg;
    } catch (err) {
      if (seq !== renderSeq) return;
      node.innerHTML = "";
      const box = document.createElement("div");
      box.className = "mermaid-error";
      box.textContent = "Mermaid 圖表語法錯誤：\n" + (err && err.message ? err.message : err);
      node.appendChild(box);
    }
  }
  preview.parentElement.scrollTop = scrollTop;
  anchors = null; // Mermaid 畫完高度會變，位置要重算
  drawHighlight();
  if (requestedAnchor !== null) {
    scrollToAnchor(requestedAnchor);
    requestedAnchor = null;
  }
}

let renderTimer = 0;
function scheduleRender() {
  clearTimeout(renderTimer);
  renderTimer = setTimeout(render, 250);
}

// ---- 編輯狀態 ----
let revision = 0;

editor.addEventListener("input", () => {
  revision++;
  if (host) host.postMessage({ type: "edit", revision });
  lineTops = null;
  if (hl) selectFromCaret(); // 打字時反色跟著游標所在的那一行
  scheduleRender();
});

// ---- 捲動同步 ----
const pane = preview.parentElement;
let lineTops = null; // 編輯區每一行（含自動換行）距離頂端的像素
let anchors = null;  // 預覽裡每個區塊：[{ line, top }]

// 用一個看不到的複本排出同樣的換行，量出每一行在編輯區的高度
const mirror = document.createElement("div");
mirror.id = "editor-mirror";
document.body.appendChild(mirror);

function getLineTops() {
  if (lineTops) return lineTops;
  mirror.style.width = editor.clientWidth + "px";
  mirror.replaceChildren(...editor.value.split("\n").map((text) => {
    const div = document.createElement("div");
    div.textContent = text || " ";
    return div;
  }));
  lineTops = [...mirror.children].map((div) => div.offsetTop);
  lineTops.push(mirror.scrollHeight); // 最後一行的底部
  mirror.replaceChildren();
  return lineTops;
}

function getAnchors() {
  if (anchors) return anchors;
  const base = pane.getBoundingClientRect().top - pane.scrollTop;
  const list = [{ line: 0, top: 0 }];
  for (const el of preview.querySelectorAll("[data-line]")) {
    const line = +el.dataset.line;
    const top = el.getBoundingClientRect().top - base;
    const last = list[list.length - 1];
    if (line > last.line && top >= last.top) list.push({ line, top }); // 只留行數和位置都往下走的
  }
  list.push({ line: getLineTops().length - 1, top: pane.scrollHeight });
  return (anchors = list);
}

// 在一串由小到大的點之間做線性內插
function interpolate(points, value, from, to) {
  let i = 0;
  while (i < points.length - 2 && points[i + 1][from] <= value) i++;
  const a = points[i], b = points[i + 1];
  const span = b[from] - a[from];
  return a[to] + (span > 0 ? ((value - a[from]) / span) * (b[to] - a[to]) : 0);
}

function editorYToLine(y) {
  const tops = getLineTops().map((top, line) => ({ line, top }));
  return interpolate(tops, y, "top", "line");
}
function lineToEditorY(line) {
  const tops = getLineTops().map((top, l) => ({ line: l, top }));
  return interpolate(tops, line, "line", "top");
}

const atBottom = (el) => el.scrollTop + el.clientHeight >= el.scrollHeight - 2;

// 正在被使用者捲的那一邊；另一邊被程式帶著捲時發出的 scroll 事件要忽略，不然會互相拉扯
let scrollLeader = null;
let leaderTimer = 0;
function lead(side) {
  if (scrollLeader && scrollLeader !== side) return false;
  scrollLeader = side;
  clearTimeout(leaderTimer);
  leaderTimer = setTimeout(() => (scrollLeader = null), 150);
  return true;
}

editor.addEventListener("scroll", () => {
  if (!lead("editor")) return;
  if (atBottom(editor)) { pane.scrollTop = pane.scrollHeight; return; }
  const line = editorYToLine(editor.scrollTop);
  pane.scrollTop = interpolate(getAnchors(), line, "line", "top");
});

pane.addEventListener("scroll", () => {
  if (!lead("preview")) return;
  if (atBottom(pane)) { editor.scrollTop = editor.scrollHeight; return; }
  const line = interpolate(getAnchors(), pane.scrollTop, "top", "line");
  editor.scrollTop = lineToEditorY(line);
});

window.addEventListener("resize", () => {
  lineTops = null;
  anchors = null;
  if (waitingForLayout && editor.clientWidth > 0) render();
  else drawHighlight();
});

// ---- 點擊反色 ----
// hl 記的是原始文字的行號範圍 [start, end)；兩邊的反色位置都從這裡算出來
const editorHl = document.getElementById("editor-hl");
const previewHl = document.createElement("div");
previewHl.className = "line-hl";
pane.appendChild(previewHl);
let hl = null;

// 範圍包住 line 的區塊裡，挑最小的那個（例如表格裡挑那一列，不挑整張表）
function blockForLine(line) {
  let best = null;
  for (const el of preview.querySelectorAll("[data-line]")) {
    const s = +el.dataset.line, e = +el.dataset.lineEnd;
    if (s <= line && line < e && (!best || e - s <= best.end - best.start)) best = { el, start: s, end: e };
  }
  return best;
}

function blockForRange(start, end) {
  return [...preview.querySelectorAll("[data-line]")].find(
    (el) => +el.dataset.line === start && +el.dataset.lineEnd === end) || blockForLine(start)?.el;
}

function selectFromCaret() {
  const line = editor.value.slice(0, editor.selectionStart).split("\n").length - 1;
  hl = { start: line, end: line + 1, editorOnly: true };
  drawHighlight();
}

function drawHighlight() {
  if (!hl) return;
  // 左邊：編輯區裡那幾行
  const tops = getLineTops();
  const s = Math.min(hl.start, tops.length - 2), e = Math.min(hl.end, tops.length - 1);
  Object.assign(editorHl.style, {
    display: "block", left: "0", width: editor.clientWidth + "px",
    top: tops[s] - editor.scrollTop + "px", height: tops[e] - tops[s] + "px",
  });

  // 右邊：對應的區塊。從左邊點的，用行號找；從右邊點的，用原本那個區塊的行號範圍找
  const el = hl.editorOnly ? blockForLine(hl.start)?.el : blockForRange(hl.start, hl.end);
  if (!el) { previewHl.style.display = "none"; return; }
  // 左側橘線要讓開文字：一般區塊往左多讓 10px；清單項目從清單左緣開始，連項目符號、編號一起包進去
  const paneRect = pane.getBoundingClientRect(), r = el.getBoundingClientRect();
  const x = el.tagName === "LI" ? el.parentElement.getBoundingClientRect().left : r.left - 10;
  Object.assign(previewHl.style, {
    display: "block",
    left: x - paneRect.left + pane.scrollLeft + "px", width: r.right - x + "px",
    top: r.top - paneRect.top + pane.scrollTop + "px", height: r.height + "px",
  });
}

editor.addEventListener("click", selectFromCaret);
editor.addEventListener("scroll", drawHighlight);

preview.addEventListener("click", (e) => {
  const el = e.target.closest("[data-line]");
  if (!el) return;
  hl = { start: +el.dataset.line, end: +el.dataset.lineEnd, editorOnly: false };
  drawHighlight();
});

document.addEventListener("keydown", (e) => {
  if (!host || !e.ctrlKey || e.altKey) return;
  const key = e.key.toLowerCase();
  if (key === "s") {
    e.preventDefault();
    host.postMessage({ type: "save" });
  } else if (!e.shiftKey && (key === "o" || key === "w")) {
    e.preventDefault();
    host.postMessage({ type: key === "o" ? "open" : "close" });
  }
});

// 預覽裡的連結：頁內錨點自己捲動，外部網址交給預設瀏覽器
function scrollToAnchor(fragment) {
  let id;
  try {
    id = decodeURIComponent(fragment);
  } catch {
    return;
  }
  const target = document.getElementById(id);
  if (target && preview.contains(target)) target.scrollIntoView();
}

preview.addEventListener("click", (e) => {
  const a = e.target.closest("a[href]");
  if (!a) return;
  e.preventDefault();
  const href = a.getAttribute("href");
  if (href.startsWith("#")) {
    scrollToAnchor(href.slice(1));
  } else if (host) {
    host.postMessage({ type: "link", href });
  }
});

// ---- 分隔線拖曳 ----
splitter.addEventListener("pointerdown", (e) => {
  e.preventDefault();
  splitter.setPointerCapture(e.pointerId);
  splitter.classList.add("dragging");
  document.body.classList.add("dragging");
});
splitter.addEventListener("pointermove", (e) => {
  if (!splitter.hasPointerCapture(e.pointerId)) return;
  const step = 5;
  const position = (e.clientX * 100) / window.innerWidth;
  const snapped = Math.round(position / step) * step;
  const width = Math.min(85, Math.max(15, snapped)) + "%";
  if (editorWrap.style.width === width) return;
  editorWrap.style.width = width;
  lineTops = null;
  anchors = null;
  drawHighlight();
});
splitter.addEventListener("pointerup", (e) => {
  splitter.releasePointerCapture(e.pointerId);
  splitter.classList.remove("dragging");
  document.body.classList.remove("dragging");
});

// ---- 和 MdPreview.exe 溝通 ----
if (host) {
  host.addEventListener("message", (e) => {
    const msg = e.data;
    if (msg.type === "load") {
      localImageUrl = msg.imageUrl;
      editor.value = msg.text;
      editor.readOnly = false;
      requestedAnchor = msg.anchor ?? null;
      render();
    } else if (msg.type === "anchor") {
      if (waitingForLayout) requestedAnchor = msg.anchor;
      else scrollToAnchor(msg.anchor);
    }
  });
  host.postMessage({ type: "ready" });
} else {
  // 直接用瀏覽器打開 index.html 時（測試用），載入範例內容
  fetch(new URLSearchParams(location.search).get("sample") || "sample.md").then((r) => (r.ok ? r.text() : "# MdPreview\n\n找不到 sample.md")).then((t) => {
    editor.value = t;
    editor.readOnly = false;
    render();
  });
}

// 給 exe 關閉視窗時取文字用
window.getEditorState = () => ({ text: editor.value, revision });
