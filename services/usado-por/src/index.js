// Worker "Usado por" de GxBrain: POST /registrar con el token de GitHub del usuario.

import { leerIdentidad } from './github.js';
import { extraerToken, usuarioDesdeGitHub } from './logica.js';
import { registrar } from './registro.js';

const MAX_CUERPO = 1024;

function responder(estado, datos) {
  return Response.json(datos, { status: estado, headers: { 'Cache-Control': 'no-store' } });
}

async function cuerpoDemasiadoGrande(request) {
  if (Number(request.headers.get('Content-Length') || 0) > MAX_CUERPO) return true;
  if (!request.body) return false;
  const lector = request.body.getReader();
  let total = 0;
  for (;;) {
    const { done, value } = await lector.read();
    if (done) return false;
    total += value.byteLength;
    if (total > MAX_CUERPO) {
      await lector.cancel();
      return true;
    }
  }
}

async function dentroDelLimite(env, clave) {
  if (!env.LIMITE) return true;
  const { success } = await env.LIMITE.limit({ key: clave });
  return success;
}

export default {
  async fetch(request, env) {
    if (new URL(request.url).pathname !== '/registrar') return responder(404, { error: 'No encontrado.' });
    if (request.method !== 'POST') return responder(405, { error: 'Solo POST.' });
    if (await cuerpoDemasiadoGrande(request)) return responder(413, { error: 'Cuerpo demasiado grande.' });

    const token = extraerToken(request.headers.get('Authorization'));
    if (!token) return responder(401, { error: 'Falta un token de GitHub válido.' });

    if (!env.GITHUB_REPO_TOKEN || !env.REPO_OWNER || !env.REPO_NAME || !env.REPO_BRANCH) {
      console.error('Falta configuración: GITHUB_REPO_TOKEN, REPO_OWNER, REPO_NAME o REPO_BRANCH.');
      return responder(500, { error: 'Servicio sin configurar.' });
    }

    try {
      // Límite por IP antes de consultar a GitHub, y por login después.
      const ip = request.headers.get('CF-Connecting-IP') || 'sin-ip';
      if (!(await dentroDelLimite(env, `ip:${ip}`))) return responder(429, { error: 'Demasiadas solicitudes.' });

      const identidad = await leerIdentidad(token);
      if (!identidad) return responder(401, { error: 'GitHub rechazó el token.' });
      const usuario = usuarioDesdeGitHub(identidad);
      if (!usuario) return responder(422, { error: 'Cuenta de GitHub no utilizable.' });

      if (!(await dentroDelLimite(env, `login:${usuario.login}`))) {
        return responder(429, { error: 'Demasiadas solicitudes.' });
      }

      const { nuevo } = await registrar(env, usuario, new Date().toISOString());
      return responder(200, { ok: true, nuevo });
    } catch (error) {
      // Los mensajes de error no incluyen tokens.
      console.error('No se pudo registrar:', error.message);
      return responder(502, { error: 'No se pudo registrar en este momento.' });
    }
  },
};
