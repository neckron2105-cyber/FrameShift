<p align="center">
  <img src="src/MonitorFlow.App/Assets/FrameShiftLogo.png" alt="Logo de FrameShift" width="96" />
</p>

<h1 align="center">FrameShift</h1>

<p align="center">
  Aplicación nativa de Windows 11 para cambiar sin esfuerzo entre <strong>Escritorio ↔ TV de Sala</strong>, con perfiles multi-monitor, HDR, audio, Modo Consola y automatización para controles.
</p>

<p align="center">
  <a href="README.md">English</a> · <strong>Español</strong> · <a href="docs/HOW_TO_USE.es.md"><strong>Guía de uso →</strong></a>
</p>

<p align="center">
  <a href="https://github.com/neckron2105-cyber/FrameShift/actions/workflows/ci.yml">
    <img src="https://github.com/neckron2105-cyber/FrameShift/actions/workflows/ci.yml/badge.svg" alt="Estado de CI" />
  </a>
  <a href="https://github.com/neckron2105-cyber/FrameShift/releases">
    <img src="https://img.shields.io/github/v/release/neckron2105-cyber/FrameShift?include_prereleases&label=Release" alt="Última versión" />
  </a>
  <a href="LICENSE">
    <img src="https://img.shields.io/badge/Licencia-MIT-blue.svg" alt="Licencia MIT" />
  </a>
  <img src="https://img.shields.io/badge/Plataforma-Windows%2011%20x64-0078D6.svg" alt="Windows 11 x64" />
  <img src="https://img.shields.io/badge/.NET-10%20%7C%20WinUI%203-512BD4.svg" alt=".NET 10 | WinUI 3" />
</p>

---

## Vista previa

<p align="center">
  <img src="docs/images/main-window.png" alt="Ventana principal de FrameShift" width="820" />
</p>

<p align="center">
  <img src="docs/images/osd-steam-es.png" alt="Hardware OSD — Steam Big Picture" width="405" />
  &nbsp;
  <img src="docs/images/osd-xbox-es.png" alt="Hardware OSD — Xbox Game Mode" width="405" />
</p>

<p align="center">
  <img src="docs/images/controller-prompt-es.png" alt="Confirmación de 2 segundos desde el control" width="440" />
</p>

---

## Características principales

### Cambio confiable entre Escritorio, Multi-monitor y TV de Sala
- **Perfiles en 1 clic, vuelta atrás y reintento de audio:** Cambia desde la barra rápida principal, la bandeja del sistema o un atajo global (`Ctrl + Alt + P`). Incluye botón **Volver al perfil anterior** y estado separado para video y audio con **Reintentar audio** (sin parpadear las pantallas si tu TV o receptor AVR HDMI tarda unos segundos en aparecer).
- **Respeto nativo de tu configuración de Windows:** Usa `SetDisplayConfig` (`SDC_TOPOLOGY_SUPPLIED | SDC_ALLOW_PATH_ORDER_CHANGES`) para conservar por defecto tu resolución, Hz, escala DPI y HDR configurados en Windows, con sobrescritura opcional por monitor y protección que impide apagar la última pantalla activa.
- **Identificación exacta de monitores:** Prioriza siempre el ID exacto del dispositivo en Windows y solo usa el fallback EDID si es inequívoco, evitando confusiones entre dos monitores del mismo modelo.
- **Prueba segura antes de aplicar (15 s):** Previsualización no destructiva con reversión automática a los 15 segundos (pospone abrir/cerrar apps hasta confirmar) y pruebas separadas de video y audio en el asistente de Sala.

### HDR y perfiles de color calibrados
- **Control nativo de HDR en Windows 11:** Compatible con las APIs de Windows 11 24H2+ (`GET_ADVANCED_COLOR_INFO_2` / `SET_HDR_STATE`) con fallback para compilaciones anteriores.
- **Perfiles ICC/ICM de Windows HDR:** Cambia automáticamente el perfil de color calibrado (`mscms.dll`) de cada pantalla cuando HDR está activo.

### Modo Consola y Hardware OSD
- **Detección automática de vista consola:** Detecta **Steam Big Picture** y **Xbox App / Modo de Juego de Windows** con cambio automático opcional y reversión al salir, respetando siempre cambios manuales posteriores.
- **Avisos durante el juego.** El banner superior muestra el perfil, el estado del cambio, la señal de video y la salida de audio. Los clics pasan al juego y el aviso se cierra solo.

### Controles Xbox (XInput) y PlayStation (DS4 / DualSense)
- **Perfiles por control.** El cambio automático deja 5 segundos para cancelar. Puedes elegir qué hacer cuando se desconecta cada control.
- **Selector de escritorio.** Revisa las pantallas y el audio, cambia de perfil con `←` / `→` o `LB + RB + View`, o abre la lista desde el contador. Mantén `A` o `✕` durante 2 segundos para confirmar.
- **Protecciones reales de uso diario:** Cortes breves ignorados, protección contra descarga de batería en medio de un juego, bloqueo multi-control (un segundo mando no interrumpe la sesión del primero) y filtro al apagar un mando Xbox manteniendo presionado el botón Home.

### Diseño nativo y resiliencia
- **Interfaz Graphite Pro y Studio Daylight:** Tema oscuro, claro o del sistema, cambio de idioma en vivo (Español / Inglés), íconos vectoriales propios, acento dinámico extraído del fondo de pantalla y tipografía **Exo 2**.
- **Configuración protegida:** Guardada en `%AppData%\FrameShift\config.json` con respaldo automático `.bak`, validación estricta al importar JSON, conservación ante archivos dañados e inicio instantáneo con Windows mediante Tarea Programada por usuario.

---

## Descarga e instalación

1. Abre la sección de [**Releases**](https://github.com/neckron2105-cyber/FrameShift/releases).
2. Elige el paquete que prefieras (ambos son autónomos e incluyen **.NET 10** y **Windows App SDK**, sin runtimes adicionales):
   - **Instalador de Windows (Recomendado):** `FrameShift-Setup-vX.Y.Z-win-x64.exe` — instala por usuario en `%LocalAppData%\Programs\FrameShift` (sin pedir permisos de administrador) con acceso directo en el Menú Inicio y desinstalador limpio.
   - **ZIP Portable:** `FrameShift-vX.Y.Z-win-x64-portable.zip` — descomprímelo donde quieras y haz doble clic en **`Start-FrameShift.cmd`** (todas las DLLs quedan ordenadas dentro de `app\`, o puedes abrir `app\FrameShift.exe` directamente).

### Aviso sobre Windows SmartScreen
Al ser un proyecto de código abierto sin certificado de firma digital de pago, Windows Defender SmartScreen puede mostrar *"Windows protegió su PC"* la primera vez que lo ejecutes.
- Haz clic en **Más información → Ejecutar de todas formas** si deseas usar la versión precompilada.
- Cada lanzamiento oficial se compila automáticamente mediante [**GitHub Actions**](.github/workflows/release.yml) directamente desde un commit verificado de `main` e incluye `SHA256SUMS.txt`. Puedes comprobar tanto el hash SHA-256 como (en releases inmutables) la atestación verificable de GitHub antes de descomprimir:
  ```powershell
  # Verificar hash SHA-256 contra SHA256SUMS.txt
  Get-FileHash .\FrameShift-v1.0.4-win-x64-portable.zip -Algorithm SHA256

  # Verificar atestación del archivo del release (requiere GitHub CLI)
  gh release verify-asset v1.0.4 .\FrameShift-v1.0.4-win-x64-portable.zip --repo neckron2105-cyber/FrameShift
  ```
- Como segunda opinión sobre los archivos publicados de `v1.0.4`, puedes consultar los análisis independientes en VirusTotal:
  - [**Instalador de Windows (`FrameShift-Setup-v1.0.4-win-x64.exe`)**](https://www.virustotal.com/gui/file/1297378e1baa45c9841500ddb3f62266992d859141be9b57eecd04978d4cf7c4)
  - [**ZIP Portable (`FrameShift-v1.0.4-win-x64-portable.zip`)**](https://www.virustotal.com/gui/file/de75927d38a189ad0e645f6047a94155e8e43874cee86d20b7919246df6d225b)
- También puedes revisar el código y compilarlo tú mismo siguiendo las instrucciones de abajo.

---

## Requisitos

- **Sistema operativo:** Windows 11 (x64) — compatible desde Windows 10 compilación 19041+ (se recomienda Windows 11 24H2+ para control nativo de HDR).
- **Para compilar desde el código fuente:** [.NET 10 SDK (x64)](https://dotnet.microsoft.com/download/dotnet/10.0) en Windows (`dotnet --list-sdks` debe mostrar una versión `10.0`).

---

## Compilar desde el código fuente

```powershell
# 1. Clonar el repositorio
git clone https://github.com/neckron2105-cyber/FrameShift.git
cd FrameShift

# 2. Ejecutar las pruebas unitarias
dotnet test tests\MonitorFlow.Core.Tests\MonitorFlow.Core.Tests.csproj -c Release -p:Platform=x64

# 3. Publicar carpeta portable limpia en dist\ (Start-FrameShift.cmd + app\)
.\scripts\package-portable.ps1 -OutputDir dist
```

Luego haz doble clic en **`dist\Start-FrameShift.cmd`** (o `Abrir-FrameShift.bat`).

---

## Limitaciones conocidas

- **Múltiples controles Xbox idénticos en un mismo adaptador inalámbrico USB:** En algunos escenarios Windows expone controles idénticos enlazados al mismo adaptador oficial con identificadores indistinguibles; por Bluetooth o con modelos distintos sí pueden diferenciarse de forma individual.
- **HDMI-CEC en GPUs de escritorio:** Las tarjetas gráficas de escritorio NVIDIA/AMD/Intel no exponen pines HDMI-CEC a Windows. Encender o apagar automáticamente una TV por HDMI-CEC requiere hardware externo (p. ej. adaptador Pulse-Eight USB-CEC) o automatización de red/Smart TV.

---

## Estructura del proyecto

```text
├── src/
│   ├── MonitorFlow.Core/      # Motor de pantallas, HDR, audio, reglas, Modo Consola y XInput
│   └── MonitorFlow.App/       # Interfaz WinUI 3, Hardware OSD, bandeja y diálogos (genera FrameShift.exe)
├── tests/
│   ├── MonitorFlow.Core.Tests # Pruebas xUnit (reglas, identificación de pantallas, config y mandos)
│   └── Test-TrayLifecycle.ps1 # Abre la app y prueba la bandeja, los avisos y todas las páginas en ambos idiomas
├── docs/images/               # Capturas de pantalla para el README
└── .github/workflows/         # CI automático y generación de GitHub Releases portables
```

---

## Licencia, seguridad y avisos de terceros

FrameShift se distribuye bajo la [**Licencia MIT**](LICENSE).  
Para reportar una vulnerabilidad de forma privada, consulta [**SECURITY.md**](SECURITY.md).  
Consulta [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) para los créditos y licencias de bibliotecas y fuentes de terceros (incluida **Exo 2** bajo SIL OFL 1.1).
