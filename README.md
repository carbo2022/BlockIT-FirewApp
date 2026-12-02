# BlockIT FirewApp

Firewall portable para Windows 10/11 (un solo `BlockIT.exe`, sin instalación). No tiene firewall propio ni drivers: trabaja sobre el **Firewall de Windows**.

## Qué hace
- **Reglas**: arrastra carpetas o programas y BlockIT busca todos los `.exe` (también en subcarpetas). Eliges cuáles bloquear o permitir, de entrada, de salida o en ambas direcciones. Todas sus reglas llevan el prefijo `BlockIT |` y el grupo `BlockIT`, así que nunca toca reglas ajenas.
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
- **Actualización automática** desde las Releases de este repositorio.

## Publicar una versión nueva
1. Sube `<Version>` en `src/BlockIT/BlockIT.csproj` (por ejemplo, 1.0.1).
2. Haz push a `main`. GitHub Actions compila en Windows y publica la Release `v1.0.1` con `BlockIT.exe`.
3. Los BlockIT en marcha la detectan (al arrancar y cada 6 h), se actualizan y se reinician solos.

## Requisitos
Windows 10/11 con .NET Framework 4.8 (viene de serie). Hay que ejecutarlo como administrador; lo pide solo.

Configuración y registro: `BlockIT.json` y `BlockIT.log`, junto al `.exe` (o en `%APPDATA%\BlockIT` si esa carpeta no se puede escribir).
