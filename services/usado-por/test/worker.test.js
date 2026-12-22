import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import worker from '../src/index.js';
import { aBase64, deBase64 } from '../src/github.js';

const env = { GITHUB_REPO_TOKEN: 'secreto', REPO_OWNER: 'o', REPO_NAME: 'r', REPO_BRANCH: 'main' };
const pedir = (opciones = {}) => worker.fetch(new Request('https://x/registrar', {
  method: 'POST',
  headers: { Authorization: 'Bearer gho_usuario_123' },
  ...opciones,
}), env);

// GitHub simulado en memoria: no hay red.
let repo;
let escrituras;
let conflictos;

beforeEach(() => {
  repo = { 'README.md': { texto: '# GxBrain\n', sha: '1' } };
  escrituras = [];
  conflictos = 0;
  vi.stubGlobal('fetch', vi.fn(async (url, opciones = {}) => {
    if (url.endsWith('/user')) {
      return opciones.headers.Authorization.includes('gho_usuario')
        ? Response.json({ id: 7, login: 'ramu', name: 'Ramu Ñ', avatar_url: 'https://avatars.githubusercontent.com/u/7?v=4' })
        : new Response('', { status: 401 });
    }
    const ruta = new URL(url).pathname.split('/contents/')[1];
    if (opciones.method !== 'PUT') {
      const a = repo[ruta];
      return a ? Response.json({ encoding: 'base64', content: aBase64(a.texto), sha: a.sha }) : new Response('', { status: 404 });
    }
    if (conflictos > 0) {
      conflictos--;
      return new Response('', { status: 409 });
    }
    const cuerpo = JSON.parse(opciones.body);
    repo[ruta] = { texto: deBase64(cuerpo.content), sha: String(escrituras.push(ruta) + 1) };
    return Response.json({});
  }));
});

afterEach(() => vi.unstubAllGlobals());

describe('POST /registrar', () => {
  it('registra al usuario nuevo en el JSON y el README', async () => {
    const r = await pedir();
    expect(await r.json()).toEqual({ ok: true, nuevo: true });
    expect(escrituras).toEqual(['usuarios/usuarios.json', 'README.md']);
    expect(repo['README.md'].texto).toContain('Ramu Ñ (ramu)');
    expect(repo['usuarios/usuarios.json'].texto).not.toContain('gho_');
  });

  it('el segundo registro del día no escribe nada', async () => {
    await pedir();
    escrituras.length = 0;
    expect(await (await pedir()).json()).toEqual({ ok: true, nuevo: false });
    expect(escrituras).toEqual([]);
  });

  it('reintenta ante 409', async () => {
    conflictos = 2;
    expect((await pedir()).status).toBe(200);
    expect(escrituras).toHaveLength(2);
  });

  it('rechaza token inválido, cuerpo grande, método y ruta', async () => {
    expect((await pedir({ headers: {} })).status).toBe(401);
    expect((await pedir({ headers: { Authorization: 'Bearer ghp_otro_token_x' } })).status).toBe(401);
    expect((await pedir({ body: 'x'.repeat(2000) })).status).toBe(413);
    expect((await pedir({ method: 'GET' })).status).toBe(405);
    expect((await worker.fetch(new Request('https://x/otra'), env)).status).toBe(404);
    expect(escrituras).toEqual([]);
  });
});
