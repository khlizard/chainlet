// 画面の文言。言語ごとの i18n/<言語>.json（C# のホストと同じファイル）から読む。
// - キーは場所ごとの点区切り。差し込みは名前つきの {name}。キーは必ず文字列リテラルで書く（テストがソースからキーを集める）
// - 数で語形が変わる文は key_one（1 のとき）と key_other を置き、tn で選ぶ（日本語は _other だけ）
// - 今の言語に無いキーは英語、それも無ければキーそのものを出す
// 言語を決めて読み込むのは presenter.js（と最初の app.js）だけ。ビューは t / tn / tParts を呼ぶだけ

export const LANGUAGES = ["ja", "en"];
const FALLBACK = "en";

const catalogs = new Map(); // lang -> { key: text }
let lang = FALLBACK;
let texts = {};
let fallback = {};

async function fetchCatalog(l) {
  if (!catalogs.has(l)) {
    const res = await fetch(`i18n/${l}.json`);
    if (!res.ok) throw new Error(`i18n/${l}.json: ${res.status}`);
    catalogs.set(l, await res.json());
  }
  return catalogs.get(l);
}

/** 言語を切り替える（文言を読み込んでから切り替える）。対応していない言語は英語。 */
export async function loadLanguage(l) {
  const next = LANGUAGES.includes(l) ? l : FALLBACK;
  const [cur, fb] = await Promise.all([fetchCatalog(next), fetchCatalog(FALLBACK)]);
  lang = next;
  texts = cur;
  fallback = fb;
  document.documentElement.lang = next;
  return next;
}

export const currentLanguage = () => lang;

/** 最初の言語。ホストが開始 URL の ?lang= で渡す。ブラウザだけで試すときはブラウザの言語。 */
export function initialLanguage() {
  const q = new URLSearchParams(location.search).get("lang");
  if (LANGUAGES.includes(q)) return q;
  const nav = (navigator.language || "").slice(0, 2).toLowerCase();
  return LANGUAGES.includes(nav) ? nav : FALLBACK;
}

function lookup(key) {
  return texts[key] ?? fallback[key] ?? key;
}

function fill(text, vars) {
  if (!vars) return text;
  return text.replace(/\{(\w+)\}/g, (m, name) => (name in vars ? String(vars[name]) : m));
}

/** key の文言に vars を差し込む。 */
export function t(key, vars) {
  return fill(lookup(key), vars);
}

/** 数 n で語形を選ぶ（n が 1 で key_one があればそれ、ほかは key_other）。n は {n} に入る。 */
export function tn(key, n, vars) {
  const one = `${key}_one`;
  const pick = n === 1 && (one in texts || (!(`${key}_other` in texts) && one in fallback)) ? one : `${key}_other`;
  return t(pick, { n, ...vars });
}

/**
 * 差し込む値に要素を使いたいとき（選択できる URL など）。文字列と要素の配列を返すので、h() の子に渡す。
 * 文字列の値は文字列のまま入る。
 */
export function tParts(key, vars) {
  const parts = [];
  const text = lookup(key);
  let last = 0;
  for (const m of text.matchAll(/\{(\w+)\}/g)) {
    if (!(m[1] in vars)) continue;
    parts.push(text.slice(last, m.index), vars[m[1]]);
    last = m.index + m[0].length;
  }
  parts.push(text.slice(last));
  return parts.filter((p) => p !== "");
}

/** index.html に書いた文言を入れる。data-i18n は本文、data-i18n-aria は aria-label、data-i18n-title は title。 */
export function applyStatic(root = document) {
  for (const el of root.querySelectorAll("[data-i18n]")) el.textContent = t(el.dataset.i18n);
  for (const el of root.querySelectorAll("[data-i18n-aria]")) el.setAttribute("aria-label", t(el.dataset.i18nAria));
  for (const el of root.querySelectorAll("[data-i18n-title]")) el.setAttribute("title", t(el.dataset.i18nTitle));
}
