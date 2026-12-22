import { describe, expect, it } from 'vitest';
import {
  MARCA_FIN, MARCA_INICIO, escaparHtml, extraerToken, figuraEnSeccion, fusionar,
  reemplazarSeccion, renderSeccion, usuarioDesdeGitHub,
} from '../src/logica.js';

const ana = { id: 1, login: 'ana', name: 'Ana', avatar: 'https://avatars.githubusercontent.com/u/1?v=4' };

describe('token y usuario', () => {
  it('solo acepta Bearer con formato de token', () => {
    expect(extraerToken('Bearer gho_abcdefghij')).toBe('gho_abcdefghij');
    expect(extraerToken('token gho_abcdefghij')).toBeNull();
    expect(extraerToken('Bearer a b')).toBeNull();
    expect(extraerToken(null)).toBeNull();
  });

  it('valida la respuesta de GitHub y usa el login si no hay nombre', () => {
    const u = usuarioDesdeGitHub({ id: 5, login: 'pepe', name: null, avatar_url: 'https://otro.example/x.png' });
    expect(u).toEqual({ id: 5, login: 'pepe', name: 'pepe', avatar: 'https://avatars.githubusercontent.com/u/5' });
    expect(usuarioDesdeGitHub({ id: 5, login: '"><script>' })).toBeNull();
    expect(usuarioDesdeGitHub({ login: 'pepe' })).toBeNull();
  });
});

describe('fusionar', () => {
  it('agrega un usuario nuevo', () => {
    const r = fusionar([], ana, '2026-01-01T10:00:00.000Z');
    expect(r.nuevo).toBe(true);
    expect(r.lista[0].primera_vez).toBe('2026-01-01T10:00:00.000Z');
  });

  it('el mismo día no hay cambios', () => {
    const { lista } = fusionar([], ana, '2026-01-01T10:00:00.000Z');
    expect(fusionar(lista, ana, '2026-01-01T23:00:00.000Z').cambio).toBe(false);
  });

  it('otro día actualiza la última vez y conserva la primera', () => {
    const { lista } = fusionar([], ana, '2026-01-01T10:00:00.000Z');
    const r = fusionar(lista, { ...ana, login: 'ana2' }, '2026-01-02T10:00:00.000Z');
    expect(r).toMatchObject({ nuevo: false, cambio: true });
    expect(r.lista).toHaveLength(1);
    expect(r.lista[0]).toMatchObject({ login: 'ana2', primera_vez: '2026-01-01T10:00:00.000Z', ultima_vez: '2026-01-02T10:00:00.000Z' });
  });
});

describe('README', () => {
  it('escapa HTML y saltos de línea', () => {
    expect(escaparHtml('<a b="1">\n&\'')).toBe('&lt;a b=&quot;1&quot;&gt; &amp;&#39;');
    const html = renderSeccion([{ ...ana, name: `x"><img src=y> ${MARCA_FIN}` }]);
    expect(html).not.toContain('<img src=y>');
    expect(html).not.toContain(MARCA_FIN);
  });

  it('muestra avatares de 48px enlazados y el total', () => {
    const html = renderSeccion([ana, { ...ana, id: 2, login: 'beto', name: 'beto' }]);
    expect(html).toContain('href="https://github.com/ana"');
    expect(html).toContain('width="48" height="48" alt="Ana (ana)" title="Ana (ana)"');
    expect(html).toContain('?v=4&amp;s=96');
    expect(html).toContain('2 desarrolladores usan GxBrain');
    expect(renderSeccion([ana])).toContain('1 desarrollador usa GxBrain');
  });

  it('reemplaza solo lo que está entre los marcadores y respeta CRLF', () => {
    const readme = `# T\r\n${MARCA_INICIO}\r\nviejo\r\n${MARCA_FIN}\r\nfin $& $1\r\n`;
    const r = reemplazarSeccion(readme, 'uno\ndos $&');
    expect(r).toBe(`# T\r\n${MARCA_INICIO}\r\nuno\r\ndos $&\r\n${MARCA_FIN}\r\nfin $& $1\r\n`);
  });

  it('agrega la sección si no hay marcadores y falla si están rotos', () => {
    expect(reemplazarSeccion('# T\n', 'x')).toBe(`# T\n\n## Usado por\n\n${MARCA_INICIO}\nx\n${MARCA_FIN}\n`);
    expect(() => reemplazarSeccion(`# T\n${MARCA_INICIO}\n`, 'x')).toThrow();
  });

  it('detecta si el usuario ya figura', () => {
    const readme = reemplazarSeccion('# T\n', renderSeccion([ana]));
    expect(figuraEnSeccion(readme, 'ana')).toBe(true);
    expect(figuraEnSeccion(readme, 'an')).toBe(false);
  });
});
