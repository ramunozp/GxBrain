// Lógica pura (sin red): merge del JSON de usuarios, render de la sección del README y reemplazo entre marcadores.

export const MARCA_INICIO = '<!-- USADO-POR:INICIO -->';
export const MARCA_FIN = '<!-- USADO-POR:FIN -->';

const LOGIN_VALIDO = /^[A-Za-z0-9](?:[A-Za-z0-9_-]{0,38})$/;
const TOKEN_VALIDO = /^Bearer ([A-Za-z0-9_]{10,255})$/;

export function extraerToken(cabecera) {
  const m = TOKEN_VALIDO.exec(cabecera || '');
  return m ? m[1] : null;
}

export function escaparHtml(texto) {
  return String(texto)
    // Caracteres de control y saltos de línea romperían el bloque HTML dentro del Markdown.
    .replace(/[\u0000-\u001f\u007f\u2028\u2029]+/g, ' ')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&#39;');
}

/** Convierte la respuesta de GET /user en el usuario a registrar; null si no es utilizable. */
export function usuarioDesdeGitHub(datos) {
  if (!datos || !Number.isSafeInteger(datos.id) || datos.id <= 0) return null;
  if (typeof datos.login !== 'string' || !LOGIN_VALIDO.test(datos.login)) return null;
  const nombre = typeof datos.name === 'string' ? datos.name.trim().slice(0, 100) : '';
  const avatar = typeof datos.avatar_url === 'string'
    && datos.avatar_url.startsWith('https://avatars.githubusercontent.com/')
    ? datos.avatar_url
    : `https://avatars.githubusercontent.com/u/${datos.id}`;
  return { id: datos.id, login: datos.login, name: nombre || datos.login, avatar };
}

/**
 * Agrega o actualiza al usuario (identificado por id). No modifica la lista recibida.
 * cambio = false cuando ya se registró hoy: no hay que escribir nada.
 */
export function fusionar(lista, usuario, ahora) {
  const i = lista.findIndex((u) => u.id === usuario.id);
  if (i < 0) {
    return {
      lista: [...lista, { ...usuario, primera_vez: ahora, ultima_vez: ahora }],
      nuevo: true,
      cambio: true,
    };
  }
  const anterior = lista[i];
  if (String(anterior.ultima_vez).slice(0, 10) === ahora.slice(0, 10)) {
    return { lista, nuevo: false, cambio: false };
  }
  const copia = lista.slice();
  copia[i] = { ...anterior, ...usuario, ultima_vez: ahora };
  return { lista: copia, nuevo: false, cambio: true };
}

export function enlacePerfil(login) {
  return `href="https://github.com/${login}"`;
}

export function renderSeccion(lista) {
  const total = lista.length === 1
    ? '1 desarrollador usa GxBrain'
    : `${lista.length} desarrolladores usan GxBrain`;
  if (lista.length === 0) return total;
  const avatares = lista.map((u) => {
    const titulo = escaparHtml(u.name && u.name !== u.login ? `${u.name} (${u.login})` : u.login);
    const src = escaparHtml(u.avatar + (u.avatar.includes('?') ? '&' : '?') + 's=96');
    return `<a ${enlacePerfil(u.login)}><img src="${src}" width="48" height="48" alt="${titulo}" title="${titulo}"></a>`;
  });
  return `<p>\n${avatares.join('\n')}\n</p>\n\n**${total}**`;
}

/**
 * Reemplaza lo que hay entre los marcadores. Si no existe ninguno, agrega la sección al final.
 * Con marcadores rotos (falta uno o están invertidos) lanza error para no dañar el README.
 */
export function reemplazarSeccion(readme, seccion) {
  const eol = readme.includes('\r\n') ? '\r\n' : '\n';
  const bloque = `${MARCA_INICIO}\n${seccion}\n${MARCA_FIN}`.replace(/\n/g, eol);
  const i = readme.indexOf(MARCA_INICIO);
  const f = readme.indexOf(MARCA_FIN);
  if (i < 0 && f < 0) {
    return `${readme.replace(/\s*$/, '')}${eol}${eol}## Usado por${eol}${eol}${bloque}${eol}`;
  }
  if (i < 0 || f < 0 || f < i) throw new Error('Marcadores USADO-POR incompletos o invertidos en el README.');
  return readme.slice(0, i) + bloque + readme.slice(f + MARCA_FIN.length);
}

/** true si el usuario ya figura dentro de la sección del README. */
export function figuraEnSeccion(readme, login) {
  const i = readme.indexOf(MARCA_INICIO);
  const f = readme.indexOf(MARCA_FIN);
  return i >= 0 && f > i && readme.slice(i, f).includes(enlacePerfil(login));
}
