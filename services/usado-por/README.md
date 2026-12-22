# Servicio "Usado por"

Cloudflare Worker que mantiene la lista pública de usuarios de GxBrain en `ramunozp/GxBrain`.

`POST /registrar` con `Authorization: Bearer <token de GitHub del usuario>`:

1. Verifica la identidad con `GET https://api.github.com/user`. El token no se guarda ni se registra.
2. Actualiza `usuarios/usuarios.json` (id, login, nombre, avatar, primera y última vez), como máximo una vez al día por usuario.
3. Si el usuario todavía no figura, regenera en `README.md` la sección entre `<!-- USADO-POR:INICIO -->` y `<!-- USADO-POR:FIN -->`.

| Código | Significado |
|---|---|
| 200 | `{ "ok": true, "nuevo": true/false }` |
| 401 | Sin token o GitHub lo rechazó |
| 413 / 422 / 429 | Cuerpo grande / cuenta no utilizable / demasiadas solicitudes |
| 500 / 502 | Falta configuración / GitHub falló |

Pruebas sin red: `npm install` y `npm test`.

## Despliegue (una sola vez)

Requisitos: Node.js 22 o superior. Todos los comandos se ejecutan en esta carpeta (`V3.1\services\usado-por`).

### 1. Preparar el repositorio

- `ramunozp/GxBrain` debe ser público para que la lista sea visible.
- El `README.md` de la rama `main` en GitHub debería tener los dos marcadores (ya están en el `README.md` de `V3.1`). Si no están, el Worker agrega la sección al final.
- Si la rama `main` tiene protección que impide escribir directamente, el Worker no podrá actualizar la lista.
- Desde que el servicio funcione, el `README.md` y `usuarios/usuarios.json` cambian en GitHub. Antes de subir cambios locales del README, trae primero la versión de GitHub para no borrar la lista.

### 2. Crear la cuenta de Cloudflare

Regístrate en <https://dash.cloudflare.com/sign-up> (plan Free) y confirma el correo.

### 3. Crear el token de GitHub del dueño

En GitHub, con la cuenta `ramunozp`: foto de perfil → **Settings** → **Developer settings** → **Personal access tokens** → **Fine-grained tokens** → **Generate new token** (<https://github.com/settings/personal-access-tokens/new>).

- **Token name:** `gxbrain-usado-por`
- **Expiration:** la que prefieras (anota la fecha: al vencer, la lista deja de actualizarse)
- **Resource owner:** `ramunozp`
- **Repository access:** *Only select repositories* → `GxBrain`
- **Permissions** → **Repository permissions** → **Contents:** *Read and write* (*Metadata: Read-only* se agrega solo)

Pulsa **Generate token** y copia el valor. No lo guardes en ningún archivo del proyecto.

### 4. Desplegar

```powershell
npm install
npx wrangler login                              # abre el navegador; autoriza
npx wrangler deploy                             # la primera vez pide elegir el subdominio workers.dev
npx wrangler secret put GITHUB_REPO_TOKEN       # pega el token del paso 3
```

`deploy` muestra la URL, del tipo `https://gxbrain-usado-por.TU-SUBDOMINIO.workers.dev`.

### 5. Poner la URL en GxBrain

En `V3.1\Plugins\src\nexus\GxBrain.Nexus.Tools\Login\UsadoPorConfig.cs`, con `/registrar` al final:

```csharp
public const string ServiceUrl = "https://gxbrain-usado-por.TU-SUBDOMINIO.workers.dev/registrar";
```

Compila con `.\Build-GxBrain.ps1 -Config Release` e instala la nueva versión. Con `ServiceUrl` vacía el registro está desactivado.

### 6. Comprobar

Abre GeneXus con la sesión iniciada. En el log de GxBrain debe aparecer `[UsadoPor] '<usuario>' registrado en la lista pública.` y tu avatar en el README. Para ver los errores del servicio: `npx wrangler tail`.

Para forzar un nuevo envío el mismo día, borra `%APPDATA%\GxBrain\usado-por.json`.

## Cambios manuales y límites

- **Quitar a alguien:** borra su entrada de `usuarios/usuarios.json` y su enlace dentro de la sección del README. Si vuelve a iniciar sesión, se agrega de nuevo.
- Los cambios de nombre o avatar se reflejan en el README cuando entra un usuario nuevo.
- El servicio acepta cualquier token válido de GitHub: alguien podría registrarse sin usar GxBrain.
- El límite de solicitudes (10 por minuto, por IP y por usuario) es aproximado: Cloudflare lo cuenta por ubicación.
