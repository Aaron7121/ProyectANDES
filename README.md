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
| Core | — (también el bus de eventos local, `EventBus`, y el pool genérico, `Pool<T>`: ADR-025 y ADR-027) |
| Net | Core |
| Player | Core, Net |
| Climb | Core, Player, Colossus |
| Colossus | Core, Net |
| Encounter | Core, Colossus, Net |
| Rope | Core, Player, Net |
| Signal | Core, Player, Net |
| UI | todos |
| Bench | Core, Net, Player, Colossus (medición del riesgo n.º 1; el juego no lo usa) |
| World | — (horizonte por capas con paralaje, cielo y niebla; visual y local, ADR-028) |

## Persecución y huellas del gólem

En `Sandbox_Colossus`, inicia como anfitrión y acércate a la cabeza o pulsa F5. Tras Despertar, el gólem cambia de rumbo dentro de la arena. Para provocar el golpe frontal, quédate delante de la pata central a unos 15–21 m del centro del cuerpo. Sal de la huella antes de que se cierre el anillo.

- **Núcleo continuo**. El contacto directo alcanza también a quien salta.
- **Contorno discontinuo**. Es el límite de la onda. Puedes saltarla y el empuje disminuye hacia el borde.
- **Anillo móvil**. Se cierra sobre el núcleo hasta el impacto. El aviso dura al menos 1,5 s. El anfitrión descarta el daño si no pudo dar ese margen.
- **Golpe grande**. Dos anillos que se cierran juntos anuncian dos ondas. La segunda sale 2 s después de la primera y se puede saltar incluso en el centro. Solo el impacto inicial de la pata causa daño directo.
- **Sobre el coloso**. Las pisadas dejan efectos pero no restan vida ni desprenden al escalador. El anfitrión programa Sacudidas solo mientras haya alguien agarrado o de pie encima. Si baja el último durante el aviso, lo cancela. Durante la [Sacudida](Docs/ANDES-Reacciones-y-equilibrio.md), los cambios de velocidad e inclinación del apoyo pueden desequilibrarte. Puedes compensar con el stick o agarrarte. Si cruzas el borde, sales con la inercia que llevabas.
- **Durante la recuperación**. La dirección del golpe queda fija y el jugador puede aprovechar la pausa para subir.

### Ajustes y autoría

| Asset en `Assets/_Project/Tuning` | Ajustes |
| --- | --- |
| `EncounterTuning` → `hunt` | `persistentPursuit` busca al jugador en tierra más cercano cuando pierde la pista. Requiere detección y línea despejada para dirigir un ataque |
| `ColossusTuning` → `combat` | Arena circular, separación de obstáculos, giro, mirada, contactos, ataques, daño y efectos |
| `MovementTuning` | Duración del empuje, distancia e intensidad de cámara y mando |
| `ControlPreferences` | Intensidad de temblor y vibración por separado. Cero apaga cada efecto |

En `ColossusTuning → combat`, los intervalos mínimos entre inicios de golpes grandes son `massiveInterval` (16 s) y `enragedMassiveInterval` (12 s). El anfitrión usa la semilla y el número de tramo para decidir si repite la onda, con probabilidad `doubleWaveChance` (0,5) y separación `waveGap` (2 s). Si la segunda onda se solaparía con una Sacudida, se queda en una. La segunda produce un temblor de intensidad relativa `echoFeedback`, sin otra huella.

El retumbo de cámara usa `MovementTuning → impactCameraMeters`, `impactSeconds` e `impactRange`. El polvo, las piedras y la elevación de la huella se ajustan en `ColossusTuning → combat → feedback`. Cada perfil escala la respuesta con `strength` sin cambiar el daño.

Las posiciones XZ de contacto se miden en el espacio de la raíz a tamaño 1. Los clips opcionales `alertClip`, `leftTurnClip` y `rightTurnClip` se asignan en `combat`. Cada giro necesita también sus propios marcadores de apoyo en `leftTurnFeet` o `rightTurnFeet`. Los radios de daño se expresan en metros de juego. Cada apoyo de `feet` lleva el nombre del hueso para comprobar la calibración y una fase normalizada de `Caminar`. Al reexportar, comprueba los marcadores con `GolemContactTests`. El avance depende de la distancia recorrida. La caminata de prueba `Walk` conserva el circuito y solo genera efectos.

Para añadir un ataque manual, crea una entrada en `attacks` con el clip en el mismo esqueleto, sin desplazamiento de raíz, su contacto, los segundos de preparación y recuperación y el perfil de impacto. El primer ataque al alcance tiene prioridad. El clip de respaldo es `Ataque1`. El apoyo central vuelve al suelo en el fotograma 160 de 270 (59,26 %). Las variantes dirigidas aprovechan un apoyo de marcha ya previsto. El golpe masivo usa el perfil de máxima agitación.

El gólem ya tiene asignados `Alerta`, `GiroIzquierda` y `GiroDerecha`. Para reexportar los siete clips, incluido `DespertarNuevo`, sigue la [guía de animación y calibración](Assets/_Project/Art/Titans/Golem/GUIA_BLENDER_A_UNITY.md#cambiar-una-animación).

### Red y límites del prototipo

El anfitrión decide tramos locales y guarda los dos últimos para reproducir el actual y el programado. Cada tramo conserva su inicio en tiempo de servidor, rumbo, distancia de marcha y orden de ataque. Ni la cámara ni los huesos viajan por red. Cada máquina deriva los avisos del tramo. Solo el anfitrión resuelve los impactos y escribe la vida. El dueño integra el empuje con su controlador.

La arena se asume plana a la altura de la raíz. La evasión de obstáculos es local y puede atascarse en un callejón. Las grietas y piedras no cambian la colisión. Desactiva `combat.enabled` antes de entrar en Play para comparar con el circuito. El seguimiento libre amplía el recorrido fijo de ADR-017 y requiere documentar ese cambio en el TDD.

