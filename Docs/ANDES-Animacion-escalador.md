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

**Trepar a impulsos, solo en lo visible.** El plan lo ponía en el motor. Se hace en el cuerpo dibujado (`climbSurge`): la velocidad, el aliento y la red no cambian, y el tirón coincide siempre con la mano que agarra, también en los compañeros.

**Pendiente en el mismo ADR.** Coronar como estado con duración.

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
- `Escalador_Rig.blend`: malla limpia, esqueleto y controles, de donde salió el archivo de animación.
- `Escalador_Clips_v4.blend`: **el único archivo de animación**. Todos los cambios van aquí. Los `Escalador_Clips` anteriores ya no se usan.
- `scripts/1_rig.py` y `scripts/2_exportar.py`: rehacen el rig desde la malla y exportan a Unity.

En la malla original, el torso y las mangas estaban fundidos con el poncho. El script los separa y añade un relleno liso debajo para tapar los huecos.

Los controles son los huesos `IK_Mano`, `IK_Pie`, `Giro_Punta`, `Polo_Codo` y `Polo_Rodilla`. En las propiedades del hueso `Raiz` se elige si cada brazo o pierna sigue su control (1) o se rota a mano (0).

**Falta anotar en el TDD 7.1:** el origen de la malla y sus texturas, la licencia y quién validó el motivo del poncho.

## Clips de suelo

Trece clips hechos en Blender sobre su propio esqueleto, a 30 fotogramas por segundo. Tercer pase, con los cambios que pidió Joel tras probarlos en Unity el 24 de diciembre.

| Clip | Fotogramas | Uso |
| --- | --- | --- |
| `Idle` | 90, en ciclo | Respira y pasa el peso de un pie al otro |
| `Walk` | 20, en ciclo | Paso lento, a 1,6 m/s: solo con el stick a medias |
| `Run` | 18, en ciclo | Lo que se ve al **caminar** con teclado, a 3,11 m/s. Torso y brazos como en el primer pase |
| `Sprint` | 16, en ciclo | Lo que se ve al **correr** con Shift, a 5,25 m/s. Torso inclinado y brazos abiertos |
| `Stop` | 26 | Frenada suave tras esprintar al menos 0,5 s |
| `JumpIdle`, `JumpRun` | 13 | Del despegue al punto más alto |
| `Apex`, `Descend`, `Fall` | 30, 26 y 24, en ciclo | Punto alto, bajada y caída larga |
| `LandSoft`, `LandRun`, `LandHard` | 20, 18 y 40 | Aterrizar quieto, corriendo y desde más de 5 m |

- **Mismo paso en todos los ciclos.** La izquierda pisa en el fotograma 0 y la derecha a la mitad, para que las mezclas no crucen las piernas.
- **El salto no se retrasa.** El motor despega al pulsar y el estirón se ve ya en el aire.
- **En el aire manda la velocidad vertical.** La pose coincide con el arco aunque se corte el salto.
- **Salto en espejo.** Se anima con la izquierda delante; si al despegar va delante la derecha, se refleja.

### Velocidad del personaje

El escalador nuevo usa `MovementTuning_Nuevo.asset`. El cuy y el nivel siguen con `MovementTuning.asset`.

| | Antes | Ahora |
| --- | --- | --- |
| Caminar | 3,99 m/s | 3,1 m/s |
| Esprintar | 7 m/s | 5,25 m/s |
| Frenar tras esprintar | 0,14 s | 0,2 s |
| Salto largo esprintando, en llano | unos 7,4 m | unos 6 m |

**Por decidir antes de llevarlo al juego:** el salto más corto puede dejar huecos del nivel fuera de alcance. Hay que revisar la guía de distancias, o subir `sprintJumpBoost`.

### Pulir un clip

1. Abre `Escalador_Clips_v4.blend`, en `ModelosAssets/CimberNuevo/`. Cada clip es una acción del objeto `Esqueleto`.
2. Mueve los controles y ajusta las curvas. En los ciclos, el primer y el último fotograma deben ser iguales. En la fase de apoyo, `IK_Pie` avanza en línea recta: si se curva, el pie patina.
3. Guarda y exporta solo ese clip:

```powershell
& "C:\Program Files\Blender Foundation\Blender 5.3\blender.exe" -b Escalador_Clips_v4.blend -P scripts/5_exportar_clips.py -- C:/dev/ProyectANDES/Assets/_Project/Art/Escalador/Animations Run
```

`scripts/3_clips_suelo.py` escribió la primera versión y `scripts/6_ajustes_24dic.py`, `8_caminar_como_antes.py` y `9_pesos_hombro.py` aplicaron los cambios sobre los retoques de Joel. El modelo también se exporta ya desde este archivo, con `2_exportar.py`, porque lleva los hombros del poncho corregidos. Desde aquí manda el `.blend`: no hace falta volver a ejecutarlos. `scripts/4_vistas.py` mide resbalones y estiramientos y saca las hojas de poses y el vídeo.

**Falta anotar en el TDD 7.1:** los trece clips, con autoría de Claude y pulido de Joel.

**Orientación.** En Blender el personaje mira a −Y y se exporta sin girar: así mira a +Z en Unity. Si un archivo queda mirando atrás, el menú se detiene con un error.

## Clips de escalar

Trece clips, hechos para una pared a 0,32 m. Segundo pase, con los cambios que pidió Joel el 25 de diciembre. Coronar y la cuerda siguen con Mixamo.

| Clip | Fotogramas | Uso |
| --- | --- | --- |
| `ClimbUp`, `ClimbDown`, `ClimbLeft`, `ClimbRight` | 24, en ciclo | Trepar. Las diagonales salen de mezclar dos |
| `ClimbIdle`, `HangIdle` | 84 y 72, en ciclo | Quieto en la pared y colgado sin pies |
| `GrabCatch` | 26 | Agarrarse viniendo del aire: el cuerpo cae hasta estirar los brazos, rebota y se recoge |
| `GrabOneHand` | 46 | Llegar por los pelos: engancha una mano, se balancea, la mano resbala y busca la otra |
| `ClimbSlip` | 42 | Quieto en la pared, se le va un pie y vuelve a pisar |
| `WallJumpUp`, `WallJumpLeft`, `WallJumpRight` | 20 | Salto en la pared. Hacia abajo se usa `WallJumpUp` |
| `WallJumpBack` | 16 | Salto hacia atrás. Acaba en la pose de `Apex` |

- **El clip avanza con la distancia, no con el tiempo.** Usa la misma fase que las manos clavadas, así que la pose siempre va con la mano que se mueve.
- **El cuerpo tira a impulsos.** Va lento mientras una mano busca y rápido cuando ya agarró. La velocidad media es la misma.
- **Escala a 0,6 m/s** (decisión de Joel, 25 de diciembre). Antes, 0,8. El aliento baja de 5 a 3,75 por segundo, así que con la barra llena sube los mismos 16 m, en 27 s en vez de 20. Está en `ClimbTuning_Nuevo.asset`; el cuy sigue con `ClimbTuning.asset`. Subir y bajar por la cuerda usa la misma velocidad.
- **Dos brazadas y un respiro.** El cuerpo, las manos y los pies se paran entre brazadas, y cada pie sale después de la mano. Tampoco cambia la velocidad media ni el aliento.
- **Rodillas a unos 24°**, como las dejó Joel en `ClimbUp`. Antes se abrían unos 65°. La apertura sale del clip; `wallKneeOut` solo cuenta con la pierna casi recta.
- **Al agarrarse desde el aire, el stick espera** 0,5 s, o 1,1 s con una mano. Antes, con el stick pulsado, el rebote se cortaba a los 0,14 s. Saltar y soltarse responden siempre.
- **Una mano o dos.** Si llega a 4 m/s o más, se alternan. Se balancea hacia donde iba. Cada máquina lo decide por su cuenta, así que un compañero puede ver la otra variante.
- **El pie resbala** cada 3,5 a 8 s, solo quieto, con los dos pies apoyados y sin aviso de Sacudida.
- **En esas dos situaciones el clip decide qué toca la pared.** Si se retoca en Blender, el juego lo sigue sin cambiar números.
- **Cargar el salto encoge el cuerpo** hacia el lado contrario. Solo lo ve quien salta, porque la carga no viaja por la red.
- **Soltarse no es saltar.** El salto hacia atrás se reconoce por la velocidad al separarse de la pared.

Para pulirlos, usa `Escalador_Clips_v4.blend`. Contiene también los de suelo, sin cambios. `scripts/11_clips_escalar.py` los escribe en un archivo temporal, y de ahí pasan a este.

**Falta anotar en el TDD 7.1:** estos trece clips.

## Poncho

**Decisión de Joel, 25 de diciembre de 2026:** el poncho debe sentirse como una tela puesta, sin estirarse mal al correr o saltar. Debe conservar su forma, ir con el cuerpo y tapar los brazos.

**Problema de la versión anterior.** El poncho seguía a los brazos y luego se empujaba hacia fuera para taparlos. Ese empuje no tenía peso ni largo propio, así que la tela se inflaba alrededor del brazo como una manga de globo.

| Opción | Resultado |
| --- | --- |
| Cadenas sueltas (el cuy) | Pierde volumen y se hunde en el torso |
| Forma fija empujada por los brazos (24 dic) | Tapa los brazos, pero se infla y se estira |
| **Una sola tela (elegida)** | Tiene largo propio, descansa en los brazos y lo que sobra cuelga |
| Animarlo a mano en cada clip | Hay que repetirlo en cada clip y no reacciona a la Sacudida |

### Cómo funciona

`ClimberCapeCloth` simula las 12 cadenas como una sola tela:

1. **Los brazos la levantan por dentro.** Cada brazo empuja solo la tela que toca, hasta parte de la mano.
2. **El pecho y la espalda están sujetos** (`hold`), así que un brazo en alto sube su lado y no todo el poncho.
3. **Se mece aparte** (`sway`). Se queda atrás al arrancar, se abre al caer y se asienta al parar.
4. **Va a pasos fijos** (120 por segundo), para comportarse parecido a cualquier fps.

Sirve para todos los clips, también los de Mixamo, y para el brazo que mueve el IK. Es solo visual y local: no se replica nada.

### Medidas

El mismo código C# del juego, ejecutado fuera de Unity a 60 fps sobre secuencias exportadas de Blender. «Brazo fuera» va del hombro a la muñeca:

| Secuencia | Brazo fuera de la tela | Movimiento por frame (99 % de los casos) |
| --- | --- | --- |
| Correr (`Run`) | 0 % | 32 mm |
| Esprintar (`Sprint`) | 0,8 % | 42 mm |
| Girar | 0 % | 26 mm |
| Saltar | 1,6 % | 38 mm |
| Caer | 4,4 % | 37 mm |
| Subir | 1,7 % | 24 mm |
| Trepar de lado y bajar | 6,1 % | 38 mm |
| Saltos en la pared | 7,5 % | 47 mm |
| Agarrarse con una mano | 3,6 % | 37 mm |
| Resbalar el pie | 3,2 % | 22 mm |
| Colgado, con los brazos en alto | 17 % | 29 mm |

- Entre 30 y 240 fps, la tela queda de media a 1 cm de la de 60 fps.
- Cuesta unos 0,5 ms por escalador. Falta medirlo en el Profiler con cuatro. Bajar `stepsPerSecond` a 60 lo deja en la mitad, con algo más de brazo fuera.
- Las manos asoman a propósito, sobre todo al saltar y trepar.

**Conectar clips** activa la tela en `ClimberCapeTuning_NuevoForma.asset` la primera vez. Conserva el viento y cambia la inercia, los radios y las cápsulas. Después no vuelve a pisar lo que ajustes.

**Comparar:** fuera de Play, elige **ANDES › Animación › Poncho: comparar con la tela** para ver las cadenas sueltas. Repítelo para volver.

## Crear y abrir la escena de pruebas

1. Abre el proyecto en esta rama. Si el FBX o las texturas pesan menos de 1 KB, ejecuta antes `git lfs pull`.
2. En el menú, elige **ANDES › Animación › Montar escalador nuevo**. Importa el modelo como Humanoid y crea `ClimberNuevo.prefab`, una variante de `Climber.prefab`. El cuy no cambia.
3. Elige **ANDES › Animación › Conectar clips**. Importa los 26 clips, crea o completa `Escalador.controller`, crea `AnimationTuning_Nuevo.asset` y `ClimbTuning_Nuevo.asset`, y se los pone a `ClimberNuevo.prefab`. Repítelo después de reexportar el modelo o un clip.
4. Después elige **ANDES › Animación › Crear escena de pruebas**. Crea `Sandbox_Animacion`, la añade a la lista de build y la deja abierta. Si ya existe, la abre sin cambiarla.
5. Dale a Play. Arranca sola como anfitrión.

| Zona, desde el punto de aparición | Qué hay |
| --- | --- |
| Delante | Pared de 8 m con esquina interior, voladizo de 25° y cornisa para coronar |
| Derecha | Rampas de 15°, 30° y 45°, y escaleras de 10, 20 y 30 cm |
| Izquierda | Caídas de 1 a 6 m y huecos de 2, 3 y 4 m |
| Detrás | Losa que se balancea y pared que se mueve |

## Qué probar

| Prueba | Debería verse |
| --- | --- |
| Pasar de caminar a correr y a esprintar | El paso se alarga sin que se crucen las piernas |
| Soltar el stick tras esprintar | Clava el pie y se recoge con suavidad |
| Soltarlo caminando, o cambiar de sentido | No sale la frenada |
| Saltar quieto y corriendo, corto y largo | Se estira, recoge las piernas y busca el suelo antes de tocar |
| Aterrizar corriendo | Se hunde sin perder velocidad y sigue el paso |
| Trepar en las cuatro direcciones | Las manos se quedan quietas y avanzan por turnos |
| Subir sin parar | Dos brazadas y un respiro, con la vista hacia arriba |
| Saltar contra la pared y agarrarse, también con el stick pulsado | El cuerpo cae, rebota y se recoge antes de trepar |
| Repetirlo varias veces con carrerilla, y con saltos a los lados | Una de cada dos, llega con una mano y se balancea hacia donde iba |
| Saltar o soltarse durante el rebote | Responde al instante |
| Quedarse quieto en la pared unos 10 s | Se le va un pie, lo mira y vuelve a pisar |
| Mantener el salto en la pared y soltarlo hacia arriba y a los lados | Se encoge, sale estirado y se vuelve a agarrar |
| Saltar hacia atrás desde la pared, y luego solo soltarse | Al saltar empuja con las piernas; al soltarse solo cae |
| Colgarse del voladizo | Brazos estirados y piernas sueltas |
| Soltar el stick a media brazada | El cuerpo para y la mano termina su paso |
| Doblar la esquina y subir el voladizo | Las manos pasan de una cara a otra sin saltos |
| Pararse en rampas y escalones | Cada pie a su altura, con la cadera más baja |
| Arrancar, frenar y girar corriendo | El cuerpo se inclina y se endereza |
| Caer de 1 a 6 m | La cadera se hunde más cuanto mayor es la caída |
| Trepar en la pared que se mueve | Las manos no tiemblan |

La sonda de la esquina superior izquierda mide el resbalón. El objetivo es menos de 1 cm en las manos y menos de 2 cm en los pies. Se reinicia con K.

## Dónde ajustar

El escalador nuevo usa `AnimationTuning_Nuevo.asset`, `ClimberVisualTuning_Nuevo.asset`, `ClimbTuning_Nuevo.asset`, `MovementTuning_Nuevo.asset` y `ClimberCapeTuning_NuevoForma.asset`, en `Assets/_Project/Tuning/`. El cuy sigue con los suyos. Se pueden cambiar durante Play.

| Si ves esto | Cambia |
| --- | --- |
| Brazadas demasiado cortas o frenéticas | `strideLength` |
| Manos demasiado altas, bajas o juntas | `handHeight`, `handSide` |
| La mano roza la pared al avanzar | `swingHeight` |
| El tirón al trepar es flojo o exagerado | `climbSurge` (0 = avance constante) |
| Se encoge poco o mucho al cargar el salto | `jumpChargeDip` |
| Escala lento o rápido | `climbSpeed` en `ClimbTuning_Nuevo`; cambia `climbCostPerSecond` en la misma proporción |
| Quieres más o menos pausa entre brazadas | `climbRest` (0 = sin pausas) |
| Pie y mano se mueven a la vez | Sube `footDelay` |
| Todas las brazadas parecen iguales | Sube `holdVariation` |
| El pie resbala demasiado o muy poco | `slipMinSeconds`, `slipMaxSeconds` (máximo 0 = nunca) |
| El rebote se corta o frena demasiado | `catchHoldSeconds`, `oneHandHoldSeconds` en `AnimationTuning_Nuevo` |
| Llega con una mano muchas o pocas veces | `oneHandEvery`, `oneHandMinSpeed` en `AnimationTuning_Nuevo` |
| Rodillas muy abiertas o cerradas en la pared | `Polo_Rodilla` en el clip |
| Las botas se meten en la pared o no llegan | `footSurfaceOffset` |
| El cuerpo queda lejos o cerca de la pared | `climbClipWallDistance` en `AnimationTuning_Nuevo` |
| Aterrizaje blando o exagerado | `landingDipPerSpeed`, `landingFrequency` |
| La frenada no sale o sale de más | `stopMinSpeed`, `stopMinRunSeconds` |
| El personaje va lento o rápido | `walkSpeed` y `sprintSpeed` en `MovementTuning_Nuevo` |
| El poncho parece rígido o demasiado suelto | `cloth › sway` y `maxSway` en `ClimberCapeTuning_NuevoForma` |
| El pecho sube con los brazos | Sube `cloth › hold`, los dos últimos números |
| Asoma la manga | Sube `cloth › armRadius`; si es al mover rápido, sube `armLead` |
| Se mece demasiado rato al parar | Sube `cloth › swayDamping` |
| El poncho cuesta demasiado | Baja `cloth › stepsPerSecond` a 60 |
| Demasiada inclinación | `leanDegreesPerSpeed`, `maxLeanDegrees` |
| Quieres comparar con los pies de antes | `groundWeight` en 0 |

## Límites de esta entrega

- Coronar, la cuerda y las reacciones a golpes siguen con los clips de Mixamo.
- El pompón tiene hueso, pero todavía no se mueve solo.
- La palma conserva el giro del clip.
- Falta probarla en Multiplayer Play Mode con 2 y 4 jugadores.
