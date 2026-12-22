// Acceso a la API REST de GitHub: identidad del usuario y lectura/escritura de archivos (contents API).

const API = 'https://api.github.com';

export class ErrorGitHub extends Error {
  constructor(mensaje, estado) {
    super(mensaje);
    this.estado = estado;
  }
}

function cabeceras(token, accept = 'application/vnd.github+json') {
  return {
    Authorization: `Bearer ${token}`,
    Accept: accept,
    'User-Agent': 'GxBrain-UsadoPor',
    'X-GitHub-Api-Version': '2022-11-28',
  };
}

export function aBase64(texto) {
  const bytes = new TextEncoder().encode(texto);
  let binario = '';
  for (let i = 0; i < bytes.length; i += 0x8000) {
    binario += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
  }
  return btoa(binario);
}

export function deBase64(base64) {
  const binario = atob(base64.replace(/\s/g, ''));
  return new TextDecoder().decode(Uint8Array.from(binario, (c) => c.charCodeAt(0)));
}

/** GET /user con el token del usuario. Devuelve null si GitHub no lo acepta. El token no se guarda. */
export async function leerIdentidad(token) {
  const r = await fetch(`${API}/user`, { headers: cabeceras(token) });
  if (r.status === 401) return null;
  if (!r.ok) throw new ErrorGitHub(`GET /user respondió ${r.status}`, r.status);
  return r.json();
}

function urlArchivo(env, ruta) {
  return `${API}/repos/${env.REPO_OWNER}/${env.REPO_NAME}/contents/${ruta}`;
}

/** Devuelve { texto, sha } o null si el archivo no existe. */
export async function leerArchivo(env, ruta) {
  const url = `${urlArchivo(env, ruta)}?ref=${encodeURIComponent(env.REPO_BRANCH)}`;
  const r = await fetch(url, { headers: cabeceras(env.GITHUB_REPO_TOKEN) });
  if (r.status === 404) return null;
  if (!r.ok) throw new ErrorGitHub(`Lectura de ${ruta} respondió ${r.status}`, r.status);
  const datos = await r.json();
  if (datos.encoding === 'base64') return { texto: deBase64(datos.content), sha: datos.sha };

  // Sobre 1 MB la contents API no incluye el contenido: se pide en crudo.
  const crudo = await fetch(url, { headers: cabeceras(env.GITHUB_REPO_TOKEN, 'application/vnd.github.raw+json') });
  if (!crudo.ok) throw new ErrorGitHub(`Lectura cruda de ${ruta} respondió ${crudo.status}`, crudo.status);
  return { texto: await crudo.text(), sha: datos.sha };
}

/** Crea o actualiza. Devuelve false ante conflicto (el archivo cambió entre la lectura y la escritura). */
export async function escribirArchivo(env, ruta, texto, sha, mensaje) {
  const r = await fetch(urlArchivo(env, ruta), {
    method: 'PUT',
    headers: { ...cabeceras(env.GITHUB_REPO_TOKEN), 'Content-Type': 'application/json' },
    body: JSON.stringify({ message: mensaje, content: aBase64(texto), branch: env.REPO_BRANCH, ...(sha ? { sha } : {}) }),
  });
  // 409: sha desactualizado. 422: otro creó el archivo mientras tanto (falta el sha).
  if (r.status === 409 || r.status === 422) return false;
  if (!r.ok) throw new ErrorGitHub(`Escritura de ${ruta} respondió ${r.status}`, r.status);
  return true;
}
