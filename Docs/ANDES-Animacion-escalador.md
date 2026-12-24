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

## Crear y abrir la escena de pruebas

1. Abre el proyecto en esta rama.
2. En el menú, elige **ANDES › Animación › Crear escena de pruebas**. Crea `Sandbox_Animacion`, la añade a la lista de build y la deja abierta. Si ya existe, la abre sin cambiarla.
3. Dale a Play. Arranca sola como anfitrión.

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

Todo está en `Assets/_Project/Tuning/ClimberVisualTuning.asset`, y se puede cambiar durante Play.

| Si ves esto | Cambia |
| --- | --- |
| Brazadas demasiado cortas o frenéticas | `strideLength` |
| Manos demasiado altas, bajas o juntas | `handHeight`, `handSide` |
| La mano roza la pared al avanzar | `swingHeight` |
| Aterrizaje blando o exagerado | `landingDipPerSpeed`, `landingFrequency` |
| Demasiada inclinación | `leanDegreesPerSpeed`, `maxLeanDegrees` |
| Quieres comparar con los pies de antes | `groundWeight` en 0 |

## Límites de esta entrega

- Los clips siguen siendo los de Mixamo sobre el cuy. El de trepar solo sube, así que el torso aún no acompaña a cada mano, y menos de lado.
- Los dedos no se cierran y la palma conserva el giro del clip.
- Falta probarla en Multiplayer Play Mode con 2 y 4 jugadores.
