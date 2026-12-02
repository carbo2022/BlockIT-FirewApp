# BlockIT FirewApp

Firewall portable para Windows 10/11 (un solo `BlockIT.exe`, sin instalación). No tiene firewall propio ni drivers: trabaja sobre el **Firewall de Windows**.

*Portable Windows 10/11 application firewall front-end. A single `BlockIT.exe`, no installer, no drivers: it manages the built-in **Windows Firewall**. English summary below.*

**[Descargar la última versión](https://github.com/carbo2022/BlockIT-FirewApp/releases/latest)** · [Política de firma de código](CODE_SIGNING_POLICY.md) · [Licencia MIT](LICENSE)

## Qué hace
- **Reglas**: arrastra carpetas o programas y BlockIT busca todos los `.exe` (también en subcarpetas). Eliges cuáles bloquear o permitir, de entrada, de salida o en ambas direcciones. Todas sus reglas llevan el prefijo `BlockIT -` y el grupo `BlockIT`, así que nunca toca reglas ajenas.
- **Conexiones activas**: conexiones TCP abiertas ahora mismo (programa, IP, nombre DNS y puerto), con bloqueo en un clic.
- **Actividad**: conexiones salientes en tiempo real, permitidas y bloqueadas (registro de Seguridad de Windows, eventos 5156/5157).
- **Modos**:
  - *Solo reglas*: aplica tus reglas, sin vigilar.
  - *Aprendizaje*: anota qué programas se conectan, para crear después la lista de permitidos.
  - *Solo avisar*: avisa cuando un programa nuevo (que no sea de Windows) se conecta. No bloquea.
  - *Protegido*: bloquea la salida de todo lo que no esté permitido y pregunta por cada programa nuevo (permitir siempre, permitir 1 hora o bloquear).
- **Botón de pánico**: corta todo el tráfico saliente al momento.
- Exportar e importar reglas en JSON, firma digital de cada programa, inicio con Windows (tarea programada, sin aviso de UAC) e icono en la bandeja.
- **Restaurar Windows**: quita todo lo de BlockIT y deja el firewall como estaba.
- **Actualizaciones desde el programa**: al abrir BlockIT avisa si hay una versión nueva en las Releases de este repositorio y se actualiza con un clic (el aviso se puede desactivar).

BlockIT siempre pide confirmación antes de cambiar la configuración del sistema: la política de salida del firewall, la auditoría de conexiones o el inicio con Windows.

## Requisitos
Windows 10/11 con .NET Framework 4.8 (viene de serie). Hay que ejecutarlo como administrador; lo pide solo.

Configuración y registro: `BlockIT.json` y `BlockIT.log`, junto al `.exe` (o en `%APPDATA%\BlockIT` si esa carpeta no se puede escribir).

## Desinstalar
BlockIT no se instala, pero sí cambia el Firewall de Windows. Para dejarlo todo como estaba:
1. Abre BlockIT → **Ajustes → "Restaurar Windows (quitar todo lo de BlockIT)"**. Quita todas sus reglas, restaura la política de salida, desactiva la auditoría de conexiones y el inicio con Windows.
2. Cierra BlockIT (icono de la bandeja → **Salir**).
3. Borra `BlockIT.exe`, `BlockIT.json` y `BlockIT.log`.

## Privacidad
BlockIT no recoge ni envía datos personales ni de uso a nadie. Las únicas conexiones que hace por su cuenta son:
- **Comprobar actualizaciones**: consulta `api.github.com` (Releases de este repositorio) y descarga de GitHub el nuevo `BlockIT.exe`. Solo se envía la petición HTTP normal (IP y versión de BlockIT en el User-Agent). Se puede desactivar en **Ajustes → Al abrir BlockIT, avisar si hay una versión nueva**. La [declaración de privacidad de GitHub](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement) se aplica a esas peticiones.
- **Resolver nombres (DNS)** en la pestaña Conexiones: hace búsquedas DNS inversas de las IPs remotas con el DNS configurado en Windows. Se puede desactivar con la casilla "Resolver nombres (DNS)".

Toda la información (reglas, programas aprendidos, actividad) se queda en el equipo.

## Firma de código
Las versiones de Windows se firman con firma de código gratuita proporcionada por [SignPath.io](https://about.signpath.io), con certificado de [SignPath Foundation](https://signpath.org) (pendiente de aprobación). Detalles y roles del equipo: [CODE_SIGNING_POLICY.md](CODE_SIGNING_POLICY.md).

## Publicar una versión nueva (mantenedores)
1. Sube `<Version>` en `src/BlockIT/BlockIT.csproj` (por ejemplo, 1.0.2).
2. Haz push a `main`. GitHub Actions compila en Windows y, si la firma está configurada, envía el `.exe` a SignPath para firmarlo (requiere aprobación manual). Después publica la Release `v1.0.2`.
3. Los BlockIT avisan de la versión nueva al abrirse (y cada 6 h si siguen abiertos). Con un clic se descargan, se sustituyen y se vuelven a abrir.

---

## English summary
BlockIT FirewApp is a free, open-source (MIT) portable front-end for the built-in Windows Firewall:
- Drag & drop folders/programs to create allow/block rules (recursive `.exe` search with preview). Rules are tagged `BlockIT -` / group `BlockIT`, so third-party rules are never touched.
- Live TCP connections view, real-time outbound activity (Windows Security log events 5156/5157), learning mode, notify-only mode and a protected (default-deny outbound) mode with per-program prompts.
- Panic button (block all outbound traffic), JSON import/export, tray icon, optional start with Windows.
- **Restore Windows** button that removes everything BlockIT changed. See *Desinstalar* above for uninstall steps.
- Update notification from this repository's GitHub Releases; the user installs the update with one click.
- **Privacy:** BlockIT does not collect or send personal or usage data. It only contacts GitHub to check for updates (can be disabled in Settings) and performs reverse DNS lookups in the Connections tab (can be disabled).
- Built from source by GitHub Actions on `windows-latest`. Code signing policy: [CODE_SIGNING_POLICY.md](CODE_SIGNING_POLICY.md).
