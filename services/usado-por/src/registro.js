// Registro de un usuario en el repositorio: usuarios/usuarios.json y la sección del README.

import { escribirArchivo, leerArchivo } from './github.js';
import { figuraEnSeccion, fusionar, reemplazarSeccion, renderSeccion } from './logica.js';

const RUTA_DATOS = 'usuarios/usuarios.json';
const RUTA_README = 'README.md';
const INTENTOS = 5;

async function conReintento(accion) {
  for (let intento = 1; intento <= INTENTOS; intento++) {
    const resultado = await accion();
    if (resultado !== null) return resultado;
    await new Promise((ok) => setTimeout(ok, intento * 200 + Math.random() * 200));
  }
  throw new Error('Conflicto persistente al escribir en el repositorio.');
}

async function leerDatos(env) {
  const archivo = await leerArchivo(env, RUTA_DATOS);
  if (!archivo) return { lista: [], sha: null };
  // Si el JSON está dañado, parse lanza y no se sobrescribe nada.
  const lista = JSON.parse(archivo.texto);
  if (!Array.isArray(lista)) throw new Error(`${RUTA_DATOS} no contiene una lista.`);
  return { lista, sha: archivo.sha };
}

function guardarDatos(env, usuario, ahora) {
  return conReintento(async () => {
    const { lista, sha } = await leerDatos(env);
    const r = fusionar(lista, usuario, ahora);
    if (!r.cambio) return r;
    const texto = JSON.stringify(r.lista, null, 2) + '\n';
    const mensaje = r.nuevo ? `Usado por: agrega ${usuario.login}` : `Usado por: última vez de ${usuario.login}`;
    return (await escribirArchivo(env, RUTA_DATOS, texto, sha, mensaje)) ? r : null;
  });
}

// El README se reescribe solo si el usuario todavía no figura (usuario nuevo o escritura anterior fallida).
function asegurarEnReadme(env, usuario) {
  return conReintento(async () => {
    const readme = await leerArchivo(env, RUTA_README);
    if (!readme) throw new Error('El repositorio no tiene README.md.');
    if (figuraEnSeccion(readme.texto, usuario.login)) return false;
    // Se lee la lista DESPUÉS del README: un registro simultáneo provoca conflicto en vez de perderse.
    const { lista } = await leerDatos(env);
    const texto = reemplazarSeccion(readme.texto, renderSeccion(lista));
    return (await escribirArchivo(env, RUTA_README, texto, readme.sha, `Usado por: actualiza la lista (${usuario.login})`))
      ? true
      : null;
  });
}

export async function registrar(env, usuario, ahora) {
  const { nuevo } = await guardarDatos(env, usuario, ahora);
  await asegurarEnReadme(env, usuario);
  return { nuevo };
}
