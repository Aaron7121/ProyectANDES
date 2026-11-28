# ANDES

Coop online de 2 a 4 jugadores: el grupo escala colosos vivos que se mueven, en paisajes monumentales de Ecuador.
Prototipo de mecánicas para el **26 de febrero de 2027**.

- **GDD** (qué y por qué): https://claude.ai/artifact/P9R5G3bummtV5fuHXhgK3k
- **TDD** (cómo, cronograma, ADR, riesgos): https://claude.ai/artifact/SD9WMPHscZpXDKD3gHKBXM

## Antes de clonar

1. **Git LFS es obligatorio.** Instala Git for Windows y ejecuta una sola vez:
   ```bash
   git lfs install
   ```
   Sin esto, las imágenes, modelos y audios se suben como archivos normales y se agota la cuota.
2. **Ruta corta.** Clona en una ruta de unos 30 caracteres como máximo, por ejemplo `D:\Dev\ANDES`.
   Windows limita las rutas a 260 caracteres y Unity falla al copiar paquetes en rutas largas.
3. **Versión exacta de Unity: 6000.3.28f1** (Unity 6.3 LTS) con URP. No actualices el editor ni abras el proyecto con otra versión.

```bash
git clone https://github.com/Aaron7121/ProyectANDES.git D:/Dev/ANDES
```

## Para colaboradores

1. En GitHub abre **Issues → Assigned to you** o usa este enlace:
   <https://github.com/Aaron7121/ProyectANDES/issues?q=is%3Aopen+assignee%3A%40me>. Ahí están solo tus tareas.
2. Las tareas del nivel 2 son de los dos. Antes de empezar una parte, comenta en el issue «tomo X» para no cruzarse.
3. Rama `tipo/descripcion-corta` (por ejemplo `level2/greybox-escenario`), PR con la plantilla y `Closes #n`.
   Joel revisa y fusiona.
4. Una escena de Unity no se fusiona bien: solo una persona la edita a la vez. Lo demás va en prefabs.
5. Modelos y animación con IA permitidos y recomendados; en el PR anota la herramienta y la licencia.
   Binarios siempre por LFS.

## Estructura

```
Assets/
  _Project/
    Scripts/<Módulo>/      un Assembly Definition por módulo (ANDES.<Módulo>)
  Scenes/
  Settings/                assets de URP
```

Los módulos y sus dependencias siguen la tabla 4.3 del TDD. Un módulo solo puede usar los que tiene en su `.asmdef`;
el compilador lo impide si no.

| Módulo | Depende de |
| --- | --- |
| Core | — |
| Net | Core |
| Player | Core, Net |
| Climb | Core, Player, Colossus |
| Colossus | Core, Net |
| Encounter | Core, Colossus, Net |
| Rope | Core, Player, Net |
| Signal | Core, Player, Net |
| UI | todos |
| Bench | Core, Net, Player, Colossus (medición del riesgo n.º 1; el juego no lo usa) |

