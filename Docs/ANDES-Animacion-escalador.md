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

1. Abre `Escalador_Clips_v3.blend`, en `ModelosAssets/CimberNuevo/`. Cada clip es una acción del objeto `Esqueleto`.
2. Mueve los controles y ajusta las curvas. En los ciclos, el primer y el último fotograma deben ser iguales. En la fase de apoyo, `IK_Pie` avanza en línea recta: si se curva, el pie patina.
3. Guarda y exporta solo ese clip:

```powershell
& "C:\Program Files\Blender Foundation\Blender 5.3\blender.exe" -b Escalador_Clips_v3.blend -P scripts/5_exportar_clips.py -- C:/dev/ProyectANDES/Assets/_Project/Art/Escalador/Animations Run
```

`scripts/3_clips_suelo.py` escribió la primera versión y `scripts/6_ajustes_24dic.py`, `8_caminar_como_antes.py` y `9_pesos_hombro.py` aplicaron los cambios sobre los retoques de Joel. El modelo también se exporta ya desde este archivo, con `2_exportar.py`, porque lleva los hombros del poncho corregidos. Desde aquí manda el `.blend`: no hace falta volver a ejecutarlos. `scripts/4_vistas.py` mide resbalones y estiramientos y saca las hojas de poses y el vídeo.

**Falta anotar en el TDD 7.1:** los trece clips, con autoría de Claude y pulido de Joel.

**Orientación.** En Blender el personaje mira a −Y y se exporta sin girar: así mira a +Z en Unity. Si un archivo queda mirando atrás, el menú se detiene con un error.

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
| Trepar (clip de Mixamo) | 5,3 % | 30 mm |

- Entre 30 y 240 fps, la tela queda de media a 1 cm de la de 60 fps.
- Cuesta unos 0,5 ms por escalador. Falta medirlo en el Profiler con cuatro. Bajar `stepsPerSecond` a 60 lo deja en la mitad, con algo más de brazo fuera.
- Las manos asoman a propósito, sobre todo al saltar y trepar.

**Conectar clips de suelo** activa la tela en `ClimberCapeTuning_NuevoForma.asset` la primera vez. Conserva el viento y cambia la inercia, los radios y las cápsulas. Después no vuelve a pisar lo que ajustes.

**Comparar:** fuera de Play, elige **ANDES › Animación › Poncho: comparar con la tela** para ver las cadenas sueltas. Repítelo para volver.

## Crear y abrir la escena de pruebas

1. Abre el proyecto en esta rama. Si el FBX o las texturas pesan menos de 1 KB, ejecuta antes `git lfs pull`.
2. En el menú, elige **ANDES › Animación › Montar escalador nuevo**. Importa el modelo como Humanoid y crea `ClimberNuevo.prefab`, una variante de `Climber.prefab`. El cuy no cambia.
3. Elige **ANDES › Animación › Conectar clips de suelo**. Importa los trece clips, crea `Escalador.controller` y `AnimationTuning_Nuevo.asset`, y se los pone a `ClimberNuevo.prefab`. Repítelo después de reexportar el modelo o un clip.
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
| Soltar el stick a media brazada | El cuerpo para y la mano termina su paso |
| Doblar la esquina y subir el voladizo | Las manos pasan de una cara a otra sin saltos |
| Pararse en rampas y escalones | Cada pie a su altura, con la cadera más baja |
| Arrancar, frenar y girar corriendo | El cuerpo se inclina y se endereza |
| Caer de 1 a 6 m | La cadera se hunde más cuanto mayor es la caída |
| Trepar en la pared que se mueve | Las manos no tiemblan |

La sonda de la esquina superior izquierda mide el resbalón. El objetivo es menos de 1 cm en las manos y menos de 2 cm en los pies. Se reinicia con K.

## Dónde ajustar

El escalador nuevo usa `AnimationTuning_Nuevo.asset`, `ClimberVisualTuning_Nuevo.asset`, `MovementTuning_Nuevo.asset` y `ClimberCapeTuning_NuevoForma.asset`, en `Assets/_Project/Tuning/`. El cuy sigue con los suyos. Se pueden cambiar durante Play.

| Si ves esto | Cambia |
| --- | --- |
| Brazadas demasiado cortas o frenéticas | `strideLength` |
| Manos demasiado altas, bajas o juntas | `handHeight`, `handSide` |
| La mano roza la pared al avanzar | `swingHeight` |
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

- Escalar, coronar, la cuerda y las reacciones a golpes siguen con los clips de Mixamo. El de trepar solo sube, así que el torso aún no acompaña a cada mano, y menos de lado.
- El pompón tiene hueso, pero todavía no se mueve solo.
- La palma conserva el giro del clip.
- Falta probarla en Multiplayer Play Mode con 2 y 4 jugadores.
