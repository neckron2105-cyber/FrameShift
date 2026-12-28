# Cómo usar FrameShift

<p>
  <a href="HOW_TO_USE.md">English</a> · <strong>Español</strong> · <a href="../README.es.md">← Volver al README</a>
</p>

Esta guía recorre cada sección de **FrameShift** con capturas reales y animaciones breves para configurar el cambio **Escritorio ↔ TV de Sala**, HDR, audio, Modo Consola y automatización por control en pocos minutos.

## Contenido

1. [Inicio rápido: Escritorio ↔ Sala en 3 minutos](#1-inicio-rápido-escritorio--sala-en-3-minutos)
2. [Pantallas — Topología en vivo y cambio rápido](#2-pantallas--topología-en-vivo-y-cambio-rápido)
3. [Perfiles y prueba segura de 15 segundos](#3-perfiles-y-prueba-segura-de-15-segundos)
4. [Reglas inteligentes y perfiles por control individual](#4-reglas-inteligentes-y-perfiles-por-control-individual)
5. [Modo Consola y Hardware OSD](#5-modo-consola-y-hardware-osd)
6. [Registro de actividad y diagnóstico](#6-registro-de-actividad-y-diagnóstico)
7. [Configuración, inicio rápido y respaldos JSON](#7-configuración-inicio-rápido-y-respaldos-json)
8. [Bandeja del sistema y atajos](#8-bandeja-del-sistema-y-atajos)

---

## 1. Inicio rápido: Escritorio ↔ Sala en 3 minutos

1. **Captura tu configuración de escritorio:** Con tus monitores y altavoces de escritorio activos en Windows, abre **Displays** y haz clic en **Capture profile** (p. ej. `Desk Mode` / `Modo Trabajo`).
2. **Captura tu configuración de TV de sala:** Enciende la TV (o actívala desde la lista de **Displays**), márcala como principal, selecciona el audio HDMI de la TV o receptor AVR y vuelve a hacer clic en **Capture profile** (p. ej. `Living Room` / `Modo Sala`).
3. **Cambia en 1 clic — y vuelve atrás cuando quieras:** Usa la barra rápida de perfiles, el menú de la bandeja o `Ctrl + Alt + P`. Si la TV o receptor AVR tarda unos segundos extra en aparecer como salida de audio HDMI, FrameShift conserva tu audio anterior y muestra el botón **Retry audio** (sin parpadear las pantallas).

<p align="center">
  <img src="images/guide/workflow-desk-to-tv.gif" alt="Animación del flujo Escritorio a Sala" width="820" />
</p>

> **Consejo:** También puedes usar **Rules → Wizard: Living Room TV** para elegir tu TV, la salida de audio HDMI y si quieres abrir Steam Big Picture, con botones separados de **Test video** y **Test audio** antes de guardar.

---

## 2. Pantallas — Topología en vivo y cambio rápido

<p align="center">
  <img src="images/guide/01-displays.png" alt="Pantalla principal Displays de FrameShift" width="860" />
</p>

- **Barra rápida de perfiles (`PROFILES`):** Haz clic en cualquier perfil para aplicarlo al instante.
  - La etiqueta `1D` / `2D` indica cuántas pantallas activa el perfil.
  - El icono amarillo (`⚠`) avisa si alguna pantalla del perfil está apagada o desconectada.
  - Después de cambiar, aparece el botón **Return to `<perfil anterior>`** para deshacer el cambio en 1 clic.
- **Mapa de topología (`DISPLAY TOPOLOGY`):** Muestra las pantallas activas (`PRIMARY`, resolución y Hz) y en reposo junto con la salida de audio predeterminada actual.
- **Lista de pantallas detectadas:**
  - Ajusta en vivo **Resolución y frecuencia**, **Escala DPI** y **Modo HDR** por pantalla.
  - Activa una pantalla en reposo (**Enable display**) o desconecta un monitor secundario (**Disconnect**). FrameShift impide siempre apagar la última pantalla activa.
  - Las pantallas conocidas que estén apagadas siguen visibles en ámbar como **No signal** para poder incluirlas en perfiles y reglas.

---

## 3. Perfiles y prueba segura de 15 segundos

<p align="center">
  <img src="images/guide/02-profiles.png" alt="Editor de perfiles de FrameShift" width="860" />
</p>

Cada **Perfil** agrupa topología de pantallas, sobrescritura opcional de resolución/Hz/DPI/HDR, perfil ICC de Windows HDR, salida de audio, acciones de aplicaciones y un atajo global opcional:

- **Respeto de Windows por defecto:** Deja desmarcada la casilla **Override resolution, Hz, DPI scale, or position** para que FrameShift solo cambie qué pantallas están activas y cuál es principal, respetando la resolución, Hz, escala y HDR configurados en Windows.
- **HDR y perfiles de color ICC por monitor:** Elige *Leave unchanged*, *Enable HDR* o *Disable HDR*. Al seleccionar *Enable HDR*, podrás elegir además el perfil de color calibrado ICC/ICM de Windows para esa pantalla.
- **Audio y aplicaciones:** Baja en el editor para seleccionar el dispositivo de audio (o escribir parte del nombre, como `HDMI` o `AVR`, si el equipo está apagado) y añadir apps para abrir o cerrar automáticamente (por ejemplo `steam://open/bigpicture`).
  - **Seguridad al importar (`v1.0.1+`):** Al importar un archivo JSON compartido, todas las acciones de abrir/cerrar apps quedan **pausadas (desmarcadas)** hasta que las revises y reactives manualmente en este editor.
- **Probar 15 segundos antes de confirmar:** Haz clic en **Test (15s)** para previsualizar el perfil sin riesgo. Las aplicaciones **no** se abren ni cierran hasta pulsar **Keep profile**. Si la imagen se pierde o no confirmas en 15 segundos, FrameShift revierte automáticamente pantallas, resolución, escala, HDR y audio previos.

<p align="center">
  <img src="images/guide/workflow-test-15s.gif" alt="Animación de prueba segura de 15 segundos" width="540" />
</p>

---

## 4. Reglas inteligentes y perfiles por control individual

<p align="center">
  <img src="images/guide/03-rules.png" alt="Página de reglas inteligentes de FrameShift" width="860" />
</p>

<p align="center">
  <img src="images/guide/03b-rules-controllers.png" alt="Perfiles por control individual y reglas de conexión" width="860" />
</p>

### Disparador por control (Xbox XInput y PlayStation DS4 / DualSense)
Enciende tu control desde el sofá y pasa a la TV sin tocar ratón ni teclado:

- **Confirmación segura de 2 segundos:** Al conectar un control, aparece un selector flotante sutil. Pulsa **`←` / `→`** (cruceta, o stick izquierdo en controles Xbox) o **`LB + RB + View`** para cambiar de perfil, **mantén `A` / `✕` durante 2 segundos** para confirmar o pulsa **`B` / `○`** para cancelar.

<p align="center">
  <img src="images/controller-prompt-es.png" alt="Confirmación con control Xbox" width="415" />
  &nbsp;
  <img src="images/controller-auto-es.png" alt="Cambio automático con control PlayStation" width="415" />
</p>

- **Cambio automático.** Tienes 5 segundos para cancelar con `B` o `○`. Si desconectas el control durante la cuenta regresiva, se cancela el cambio. Si la TV todavía está apagada, FrameShift la espera hasta 2 minutos.
- **Vuelta.** Al apagar el control vuelves a donde empezaste, si elegiste restaurar. Mantén Home para apagarlo y volver al momento; si se desconecta de otra forma, FrameShift espera 10 segundos por si fue un corte.
- **Perfiles por control individual (`+ Assign controller`):**
  - Asigna un perfil diferente a cada mando (por ejemplo: control Xbox → `Modo Sala` en modo **Automatic (no prompt)**; 8BitDo / PlayStation → `Modo juego` con **Ask to confirm (2s)**).
  - Configura qué hacer al apagar ese mando: *No hacer nada*, *Restaurar el perfil anterior* o *Cambiar a un perfil concreto*.
- **Protecciones para uso real:**
  - **Protección contra batería agotada en medio de un juego:** Mantiene la pantalla activa si el control se desconecta mientras estás en un juego en pantalla completa o vista consola, y vuelve unos 10 segundos después de cerrarlos.
  - **Bloqueo multi-control:** Si el Control 1 ya activó su perfil y sigue conectado, encender un segundo mando no secuestra la sesión.
  - **Filtro del botón Xbox Home:** Mantener presionado el botón Home para apagar el control no vuelve a mostrar la ventana de conexión.

### Reglas de conexión de pantallas y juegos/apps
- **Asistente TV de Sala (`Wizard: Living Room TV`):** Configuración guiada para cambiar automáticamente al encender o apagar la TV por HDMI, con pruebas separadas de video y audio.
- **Reglas por conexión de pantalla (`New display rule`):** Activa un perfil al conectar o desconectar un monitor concreto (identificado primero por ID exacto de Windows para no confundir dos monitores del mismo modelo).
- **Reglas por juego o app (`New app/game rule`):** Cambia automáticamente al abrir un juego o lanzador y revierte al cerrarlo, respetando siempre cualquier cambio manual posterior.

---

## 5. Modo Consola y Hardware OSD

Al activar **Modo Consola**, FrameShift detecta **Steam Big Picture** y **Xbox App / Modo de Juego de Windows** y muestra un aviso superior **Hardware OSD** transparente a clics y sin robar foco a los juegos:

<p align="center">
  <img src="images/osd-steam-es.png" alt="Hardware OSD — Steam Big Picture" width="415" />
  &nbsp;
  <img src="images/osd-xbox-es.png" alt="Hardware OSD — Xbox Game Mode" width="415" />
</p>

El aviso muestra la plataforma, el perfil, la resolución, la frecuencia de actualización, HDR y la salida de audio. El símbolo y el texto indican si el cambio se completó, quedó pendiente algún ajuste o hubo un error.

---

## 6. Registro de actividad y diagnóstico

<p align="center">
  <img src="images/guide/04-activity.png" alt="Registro de actividad de FrameShift" width="860" />
</p>

- Consulta eventos con marca de hora sobre conexiones/desconexiones de pantallas, reglas disparadas, HDR, reintentos de audio y mandos.
- Usa **Check displays** para forzar una lectura inmediata del hardware detectado por Windows.
- Si necesitas reportar un fallo, revisa `%AppData%\FrameShift\crash.log` (si existe) y adjúntalo en un [Issue de GitHub](https://github.com/neckron2105-cyber/FrameShift/issues/new/choose).

---

## 7. Configuración, inicio rápido y respaldos JSON

<p align="center">
  <img src="images/guide/05-settings.png" alt="Configuración de FrameShift — Apariencia, Pantallas y Atajos" width="860" />
</p>

<p align="center">
  <img src="images/guide/05b-settings-console-backup.png" alt="Configuración de FrameShift — Sistema, Tiempos y Respaldo" width="860" />
</p>

- **Apariencia e idioma:** Cambia entre *Oscuro (Graphite Pro)*, *Claro (Studio Daylight)* o *Seguir sistema*; alterna **Español / English** al instante sin reiniciar y activa el **acento dinámico del fondo de pantalla**.
- **Protección de pantallas y ventanas:**
  - **Protect Windows resolution, Hz, DPI scale, and HDR:** Mantiene intactos los modos de Windows al cambiar solo topología.
  - **Keep active profile on display connect/disconnect:** Evita que despertar o desconectar otra pantalla sin regla altere tus monitores o audio actuales.
  - **Remember window positions per profile:** Guarda y restaura la posición de tus ventanas al cambiar entre Escritorio y Sala.
- **Sistema y bandeja:**
  - **Start with Windows:** Registra una Tarea Programada por usuario para arranque instantáneo minimizado en la bandeja (con espejo local fuera de OneDrive si aplica).
  - **Hardware Detection Timings:** Permite ajustar el *debounce* y el *cooldown* anti-bucle si un receptor HDMI tarda en estabilizarse.
- **Archivo de configuración y respaldos:** Guardado en `%AppData%\FrameShift\config.json` con respaldo `.bak` automático. Usa **Export JSON...** / **Import JSON...** para migrar o respaldar perfiles con validación estricta (si un archivo está dañado se conserva sin sobrescribirse y las acciones de apps importadas quedan pausadas hasta revisión).

---

## 8. Bandeja del sistema y atajos

| Acción | Cómo |
| --- | --- |
| Abrir el selector flotante desde cualquier app | **`Ctrl + Alt + P`** (configurable en Configuración) |
| Alternar perfil dentro del selector | Pulsar de nuevo el atajo o **`LB + RB + View`** en el control |
| Confirmar cambio desde el control | **Mantener `A` / `✕` durante 2 segundos** |
| Cambiar perfil / Volver al anterior / Reintentar audio HDMI / Pausar reglas | **Clic derecho en el icono de FrameShift en la bandeja** |
| Reabrir la ventana principal | **Doble clic** (o clic derecho → Abrir) en el icono de la bandeja |
