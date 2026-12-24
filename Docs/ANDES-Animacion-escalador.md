# ANDES. Animación del escalador: clips e IK

Propuesta de actualización del TDD y guía de prueba. Corte del 24 de diciembre de 2026, rama `feat/animacion-escalador`.

El clip manda en la pose y el ritmo. El IK solo corrige dónde se apoyan las manos y los pies.

## Propuesta: ADR-035. Contactos clavados e IK en LateUpdate

**Estado:** propuesto. Lo pide el plan que Joel aprobó el 24 de diciembre de 2026. Revisa la capa 3 del ADR-009.

**Contexto.** El IK de Animation Rigging se evaluaba antes de colocar el cuerpo, con objetivos del frame anterior. Además, cada frame proyectaba sobre la pared la mano que pedía el clip, así que la mano resbalaba al trepar. De pie no había IK.

**Decisión.**

- **IK propio de dos huesos** (`LimbSolver`), resuelto en LateUpdate con el cuerpo ya en su sitio. Sustituye a las restricciones de Animation Rigging en el escalador. El paquete sigue instalado.
- **Contactos clavados.** Al trepar, cada mano y cada pie guarda su apoyo en el espacio local de lo que agarra. Se suelta por turnos según la distancia trepada, y siempre queda una mano agarrada.
- **Pies en el suelo.** Siguen la altura y la pendiente, la cadera baja lo necesario y el pie de apoyo se clava.
- **Sin cambios en la red.** Cada máquina lo calcula con el movimiento que ya ve (ADR-002).

**Alternativa descartada.** Mantener Animation Rigging y compensar el retraso. El error depende de la velocidad del cuerpo, y crece justo en la Sacudida y el balanceo.

**Pendiente en el mismo ADR.** Trepar a impulsos y coronar como estado con duración. Aún no están hechos.

## Personaje nuevo

| Dato | Valor |
| --- | --- |
| Altura | 1,8 m con gorro, a escala 1 en Unity |
| Triángulos | 27 303 (la malla original tenía 51 661) |
| Material | Uno, a dos caras, con texturas de 2048 |
| Huesos | 78: 21 del cuerpo, 8 de los dedos, 48 del poncho y 1 del pompón |
| Brazo y pierna | 0,41 m y 0,58 m (el cuy, 0,47 y 0,53) |

Los archivos de trabajo están en `ModelosAssets/CimberNuevo/`, fuera del repositorio:

- `climberNuevo.blend`: la malla original, sin cambios.
- `Escalador_Rig.blend`: malla limpia, esqueleto y controles. Aquí se anima.
- `scripts/1_rig.py` y `scripts/2_exportar.py`: rehacen el rig desde la malla y exportan a Unity.

En la malla original, el torso y las mangas estaban fundidos con el poncho. El script los separa y añade un relleno liso debajo para tapar los huecos.

Los controles son los huesos `IK_Mano`, `IK_Pie`, `Giro_Punta`, `Polo_Codo` y `Polo_Rodilla`. En las propiedades del hueso `Raiz` se elige si cada brazo o pierna sigue su control (1) o se rota a mano (0).

**Falta anotar en el TDD 7.1:** el origen de la malla y sus texturas, la licencia y quién validó el motivo del poncho.

## Crear y abrir la escena de pruebas

1. Abre el proyecto en esta rama. Si el FBX o las texturas pesan menos de 1 KB, ejecuta antes `git lfs pull`.
2. En el menú, elige **ANDES › Animación › Montar escalador nuevo**. Importa el modelo como Humanoid y crea `ClimberNuevo.prefab`, una variante de `Climber.prefab`. El cuy no cambia.
3. Después elige **ANDES › Animación › Crear escena de pruebas**. Crea `Sandbox_Animacion`, la añade a la lista de build y la deja abierta. Si ya existe, la abre sin cambiarla.
4. Dale a Play. Arranca sola como anfitrión.

| Zona, desde el punto de aparición | Qué hay |
| --- | --- |
| Delante | Pared de 8 m con esquina interior, voladizo de 25° y cornisa para coronar |
| Derecha | Rampas de 15°, 30° y 45°, y escaleras de 10, 20 y 30 cm |
| Izquierda | Caídas de 1 a 6 m y huecos de 2, 3 y 4 m |
| Detrás | Losa que se balancea y pared que se mueve |

## Qué probar

| Prueba | Debería verse |
| --- | --- |
| Trepar en las cuatro direcciones | Las manos se quedan quietas y avanzan por turnos |
| Soltar el stick a media brazada | El cuerpo para y la mano termina su paso |
| Doblar la esquina y subir el voladizo | Las manos pasan de una cara a otra sin saltos |
| Pararse en rampas y escalones | Cada pie a su altura, con la cadera más baja |
| Arrancar, frenar y girar corriendo | El cuerpo se inclina y se endereza |
| Caer de 1 a 6 m | La cadera se hunde más cuanto mayor es la caída |
| Trepar en la pared que se mueve | Las manos no tiemblan |

La sonda de la esquina superior izquierda mide el resbalón. El objetivo es menos de 1 cm en las manos y menos de 2 cm en los pies. Se reinicia con K.

## Dónde ajustar

El escalador nuevo usa `ClimberVisualTuning_Nuevo.asset` y `ClimberCapeTuning_Nuevo.asset`, en `Assets/_Project/Tuning/`. El cuy sigue con los suyos. Se pueden cambiar durante Play.

| Si ves esto | Cambia |
| --- | --- |
| Brazadas demasiado cortas o frenéticas | `strideLength` |
| Manos demasiado altas, bajas o juntas | `handHeight`, `handSide` |
| La mano roza la pared al avanzar | `swingHeight` |
| Aterrizaje blando o exagerado | `landingDipPerSpeed`, `landingFrequency` |
| Demasiada inclinación | `leanDegreesPerSpeed`, `maxLeanDegrees` |
| Quieres comparar con los pies de antes | `groundWeight` en 0 |

## Límites de esta entrega

- Los clips siguen siendo los de Mixamo. El de trepar solo sube, así que el torso aún no acompaña a cada mano, y menos de lado.
- El pompón tiene hueso, pero todavía no se mueve solo.
- La palma conserva el giro del clip.
- Falta probarla en Multiplayer Play Mode con 2 y 4 jugadores.
