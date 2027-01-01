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

**En el mismo ADR.** Coronar es un estado con duración: ver [Coronar](#coronar).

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

**Orientación.** En Blender el personaje mira a −Y y se exporta sin girar: así mira a +Z en Unity. Si un archivo queda mirando atrás, el menú se detiene con un error. Con los pies apoyados en una pared de detrás no cuenta: ahí mira de qué lado está cada pierna.

## Clips de escalar

Trece clips, hechos para una pared a 0,32 m. Segundo pase, con los cambios que pidió Joel el 25 de diciembre. La cuerda sigue con Mixamo.

| Clip | Fotogramas | Uso |
| --- | --- | --- |
| `ClimbUp`, `ClimbDown`, `ClimbLeft`, `ClimbRight` | 24, en ciclo | Trepar. Las diagonales salen de mezclar dos |
| `ClimbIdle`, `HangIdle` | 84 y 72, en ciclo | Quieto en la pared y colgado sin pies |
| `GrabCatch` | 26 | Agarrarse viniendo del aire: el cuerpo cae hasta estirar los brazos, rebota y se recoge |
| `GrabOneHand` | 46 | Llegar por los pelos: engancha una mano, se balancea, la mano resbala y busca la otra |
| `ClimbSlip` | 42 | Quieto en la pared, se le va un pie y vuelve a pisar |
| `WallJumpUp`, `WallJumpLeft`, `WallJumpRight` | 20 | Salto en la pared. Hacia abajo se usa `WallJumpUp` |
| `WallBackTurn` | 22 | Se da la vuelta por su izquierda, como una puerta: la mano derecha aguanta, cambia de sitio al pasar y los pies pisan uno tras otro. La pared queda detrás |
| `WallBackCharge` | 60, en bucle | Espera agarrado de la mano derecha, con los pies en la pared, echado hacia fuera y mirando adonde va a saltar. Pose marcada por Joel |
| `WallJumpBack` | 18 | Salto hacia atrás: se recoge, empuja con las piernas y la mano y sale de frente. Acaba en la pose de `Apex`. El anterior está en el `.blend` como `WallJumpBack_v1` |

- **El clip avanza con la distancia, no con el tiempo.** Usa la misma fase que las manos clavadas, así que la pose siempre va con la mano que se mueve.
- **El cuerpo tira a impulsos.** Va lento mientras una mano busca y rápido cuando ya agarró. La velocidad media es la misma.
- **Escala a 0,6 m/s** (decisión de Joel, 25 de diciembre). Antes, 0,8. El aliento baja de 5 a 3,75 por segundo, así que con la barra llena sube los mismos 16 m, en 27 s en vez de 20. Está en `ClimbTuning_Nuevo.asset`; el cuy sigue con `ClimbTuning.asset`. Subir y bajar por la cuerda usa la misma velocidad.
- **Dos brazadas y un respiro.** El cuerpo, las manos y los pies se paran entre brazadas, y cada pie sale después de la mano. Tampoco cambia la velocidad media ni el aliento.
- **Rodillas a unos 24°**, como las dejó Joel en `ClimbUp`. Antes se abrían unos 65°. La apertura sale del clip; `wallKneeOut` solo cuenta con la pierna casi recta.
- **Al agarrarse desde el aire, el stick espera** 0,5 s, o 1,1 s con una mano. Antes, con el stick pulsado, el rebote se cortaba a los 0,14 s. Saltar y soltarse responden siempre.
- **Una mano o dos.** Si llega a 4 m/s o más, se alternan. Se balancea hacia donde iba. Cada máquina lo decide por su cuenta, así que un compañero puede ver la otra variante.
- **El pie resbala** cada 3,5 a 8 s, solo quieto, con los dos pies apoyados y sin aviso de Sacudida.
- **En esas dos situaciones el clip decide qué toca la pared.** Si se retoca en Blender, el juego lo sigue sin cambiar números.
- **Cargar el salto encoge el cuerpo** hacia el lado contrario, 18 cm como mucho (`jumpChargeMaxDip`), y las manos no se despegan. De espaldas a la pared no se suma nada. Solo lo ve quien salta, porque la carga no viaja por la red.
- **Soltarse no es saltar.** El salto hacia atrás se reconoce por la velocidad al separarse de la pared.

Para pulirlos, usa `Escalador_Clips_v4.blend`. Contiene también los de suelo, sin cambios. `scripts/11_clips_escalar.py` los escribe en un archivo temporal, y de ahí pasan a este.

**Falta anotar en el TDD 7.1:** estos trece clips.

## Escalar por debajo

Pedido por Joel el 25 de diciembre de 2026: bajo un techo la cabeza entraba en él y, al agarrarse, el personaje parecía teletransportarse.

| Causa | Cambio |
| --- | --- |
| A más de 17° de voladizo el cuerpo colgaba en vertical. El gorro queda unos 20 cm por encima de las manos estiradas: no cabe | En calma va pegado al techo, con los brazos estirados y los pies puestos |
| El clip era el de pared, con los codos doblados | Cinco clips propios, que entran poco a poco entre 15° y 45° por debajo de la vertical |
| Al agarrarse, la raíz da media vuelta en un fotograma, y el cuerpo la seguía girando sobre los pies | Gira sobre el pecho en 0,4 s, como en un salto de altura, desde la pose que se estaba viendo. Las manos llegan antes que los pies |
| Al soltarse de un techo inclinado se giraba hacia la cara | Sigue mirando hacia donde miraba |

| Clip | Fotogramas | Uso |
| --- | --- | --- |
| `RoofUp`, `RoofDown`, `RoofLeft`, `RoofRight` | 24, en ciclo | Avanzar bajo un techo, con la misma fase que las manos |
| `RoofIdle` | 84, en ciclo | Quieto: cuelga de los brazos y la cabeza le cae |

- **Los latigazos no cambian en la pared.** Bajo un techo se sueltan los pies y se balancea igual, pero el cuerpo cae solo hasta donde la cabeza no toca.
- **La cabeza y el pompón nunca entran.** Se tratan como dos esferas, y si hiciera falta el cuerpo se separa lo justo.
- **La llegada a la pared no cambia.** El giro nuevo solo sale a partir de 30° por debajo de la vertical.
- **Manda la dirección del personaje, no la de la cámara.** Al agarrarse a un techo, la cabeza queda hacia donde miraba. La cámara no cambia. En un voladizo de menos de 40° la cabeza va siempre arriba, como en la pared.
- **La tecla pulsada al agarrarse sigue llevando en la misma dirección hasta soltarla.** Después, los controles van con el cuerpo: W avanza hacia la cabeza. Solo bajo un techo.
- **Es solo visual**, salvo tres cosas: esa tecla, hacia dónde mira al soltarse y la espera del stick al agarrarse a un techo, 0,4 s en lugar de los 0,5 s de la pared. No se replica nada nuevo. El cuy no cambia (`roofPose` 0).

Reproducido en Blender con las mismas fórmulas, saltando desde el suelo: la cabeza queda como mínimo a 28 cm del techo al agarrarse y a 19 cm al soltarse. Falta verlo en Play y en red.

**Falta anotar en el TDD:** estos cinco clips en 7.1, y en el ADR-009 que un techo ya no hace colgar en vertical al escalador nuevo.

## Trayectoria de los saltos en la pared

Pedido por Joel el 25 de diciembre de 2026. Solo en el escalador nuevo. Falta verlo en Play y en red.

- **El salto va en curva** (`WallJumpArc`). De lado sube y cae. Hacia arriba pierde fuerza, se pasa muy poco y baja al sitio. Siempre se separa un poco de la pared y vuelve. Bajo un techo o tumbado solo se separa.
- **Termina donde antes.** No cambian la distancia, el costo ni la duración.
- **Llega con velocidad**, así que se balancea más al agarrarse.
- **Sin pared donde agarrarse, cae en cuanto se acaba.** Antes seguía recto, se paraba en el aire y luego caía. Ahora entra la animación de caer y la curva sigue con la velocidad que llevaba.
- **Si salta por encima de una repisa plana**, no se agarra a ella mientras esté por encima: corona o cae de pie.
- **Tope de altura:** un salto no sube más de `wallJumpMaxRise` (2,5 m) por más que se cargue, y lo recortado no se paga. Si la pared se acaba, tampoco sube más de lo que le faltaba. Antes salía disparado por encima del borde.
- **Al cargar se queda quieto**, apunte adonde apunte (`chargeStays`): el stick solo elige la dirección. Antes seguía trepando.
- **Salto hacia atrás:** con S y saltar pulsado se queda quieto, se da la vuelta y espera agarrado de una mano, mirando adonde va a saltar. Al soltar sale de frente. Con un toque espera a terminar el giro (`backJumpTurnSeconds`). Si mueve el stick a otro lado, vuelve a mirar a la pared.
- **Quién gira** (`ClimberVisual.Back`): mientras carga gira solo lo visible y la raíz sigue mirando a la pared. Al saltar se gira la raíz y lo visible se queda como estaba, así que no hay salto de pose.
- **Red:** la dirección del salto viaja en `RopeClimb`, que saltando no se usa. Con la curva ya no se puede deducir de la velocidad.

**Cambia lo decidido el 12 de noviembre** (seguir trepando mientras se carga) en todas las direcciones. Pedido por Joel el 25 de diciembre: GDD 0.26, sección 4.1.

## Cámara suave

Pedido por Joel el 26 de diciembre de 2026: que siga al personaje sin tirones. Solo en el escalador nuevo. Falta verlo en Play.

**De dónde salían los tirones.** Al agarrarse, girar al techo o soltarse, el personaje cambia de sitio en un frame, y la cámara iba detrás casi al instante. En profundidad no tenía ningún retardo.

- **La cámara sigue un punto propio** (`CameraFollow`), que va detrás del personaje con un muelle sin rebote. Tiene un tiempo en horizontal y otro al subir y caer.
- **Los cambios de postura van aparte** y se reparten en unas décimas. Con un salto de 1,2 m, la cámara pasa de 60 m/s de golpe a 4 m/s.
- **No se queda muy atrás:** cuanto más se aleja, más tira.
- **El encuadre automático y la anticipación arrancan despacio.** Van al mismo sitio que antes. Al saltar corriendo, la anticipación se mantiene.
- **Los obstáculos la acercan y la sueltan más despacio** (`cameraPullIn` 0,12 → 0,4; `cameraRecovery` 0,45 → 1).
- **No cambia** la distancia, el ángulo, la sensibilidad ni hacia dónde mira, y no gira al personaje. Al reaparecer corta directamente.

Referencias: el retardo de cámara con distancia máxima de [Unreal](https://dev.epicgames.com/documentation/en-us/unreal-engine/python-api/class/SpringArmComponent), el muelle crítico con ejes separados de [Fortnite](https://dev.epicgames.com/documentation/fortnite/verse-api/fortnitedotcom/scenegraphcameras/fort_dampen_translation_camera_modifier) y el análisis de cámaras de [Little Polygon](https://blog.littlepolygon.com/posts/cameras), que avisa de no retrasar demasiado en horizontal a un personaje rápido.

## Coronar

Hecho el 25 de diciembre de 2026. Falta verlo en Play y en red. Antes la raíz aparecía arriba en un frame y el clip lo disimulaba.

| Clip | Cuadros | Qué hace |
|---|---|---|
| `Mantle` | 39 | Se encoge, se cuelga del canto, empuja hasta estirar los brazos, sube la pierna derecha, pasa el peso y se yergue |
| `StandUp` | 39 | Tumbado sobre algo pisable, empuja con las manos, mete un pie, luego el otro, y se levanta |

- **Estado `Mantle`, al final de `ClimberState`.** Dura `mantleSeconds` (0,7 s) en un borde y `standUpSeconds` (0,55 s) al levantarse. A 0 es de golpe, como antes: así siguen el cuy y el juego.
- **Primero sube y luego pasa por encima** (`MantlePath`), en el espacio local de lo agarrado, así que va con el coloso. No se añade ningún dato a la red: el punto de inicio en un borde bajo viaja en `RopeClimb`, que coronando no se usa.
- **Manos y pies.** Cada mano pasa de la pared al canto y se clava ahí hasta que la cadera pasa. Los pies empujan contra la pared y se clavan arriba al pisar.
- **El control vuelve en el cuadro 27.** Quieto, termina de erguirse. Si sigue andando o salta, sale directo.
- **Se corta** con un golpe que suelta el agarre o si la superficie desaparece: cae.
- **El hueco se comprueba al empezar.** Si algo lo ocupa mientras sube, al llegar lo aparta la misma corrección que ya había de pie.
- **Mientras corona** no gasta ni recupera aliento y sigue sosteniendo a su compañero de cuerda.
- **Con el agarre aún pulsado** se queda de pie. Para volver a agarrarse hay que soltarlo y pulsarlo otra vez.

### Cuándo corona

Pedido por Joel el 25 de diciembre de 2026, para probar. Solo en el escalador nuevo.

| Situación | Qué pasa |
|---|---|
| Escalando, llega a una repisa plana (hasta 15°), escalable o no | Corona y queda de pie |
| Escalando, la cima es escalable y más inclinada | Pasa agarrado por el borde, como dice el ADR-010 |
| Andando o corriendo contra un borde de 0,45 a 1,5 m, sea o no escalable | Corona solo, sin pulsar agarre |
| En el aire, empujando hacia un borde a esa distancia de los pies | Igual. Si aún sube deprisa, espera: puede que lo pase por encima |

- **Los bordes bajos se pasan más deprisa.** El movimiento empieza ya avanzado, donde al clip le queda justo esa altura por subir (`MantlePath.StartFor`): uno de 1 m dura unos 0,5 s.
- **Llega a la cara sin pararse.** Ve el borde un poco antes, según lo rápido que va, y al terminar conserva la velocidad de andar.
- **No corona** zonas lisas, escaleras, otros escaladores, objetos que se empujan, sitios sin altura para estar de pie ni un coloso en plena Sacudida.
- **Con el agarre pulsado** ante una cara escalable más alta que el pecho, se agarra como siempre.
- Caer hasta un borde cuenta como caída: el daño se mide hasta ahí.

**Contradice el ADR-010** en las repisas planas escalables, y deja subir sin gastar aliento hasta 2,9 m con un salto. Si Joel lo aprueba, hay que pasarlo al GDD y al TDD y revisar las medidas del nivel.

Los tiempos del clip están también en `MantlePath` y `ClimberVisual.Mantle`. Puedes pulir poses en Blender sin tocarlos. Si mueves el momento en que una mano o un pie se apoya o se suelta, avísame.

**Falta anotar en el TDD:** los dos clips en 7.1 y este estado en su ADR.

## Aguantar los tirones

Decidido por Joel el 25 de diciembre de 2026, con Shadow of the Colossus como referencia: que el terreno que se mueve cueste.

| Regla | Cómo funciona |
| --- | --- |
| Lo que se mueve frena | El juego mide cuánto acelera el punto agarrado. Hasta 2,5 m/s² se trepa normal; desde ahí, cada vez más despacio, hasta el 45 %; a partir de 9 m/s² solo se aguanta |
| Siempre se puede avanzar | Fuera de la Sacudida se aguanta 0,9 s seguidos como máximo, y después hay 0,7 s para trepar |
| La Sacudida son tres latigazos | Entre uno y otro hay un respiro de 0,8 s. En el latigazo no se trepa; en el respiro se trepa a 1,6 veces la velocidad normal, unos 75 cm. Pasa de 3 a 4,6 s |
| Un tirón puede soltar una mano | A partir de 14 m/s², la mitad de las veces y con 5 s de espera entre una y otra. Baja 25 cm y se vuelve a agarrar: no puede caerse por esto |
| No hay nada que pulsar | Solo aguantar. En el latigazo no se salta, como antes; en el respiro y en los demás tirones, sí. Soltarse responde siempre |

**Cambia la regla para todos:** los respiros de la Sacudida están en `ColossusTuning`, así que también los tiene el cuy. El gasto de aliento de la Sacudida (12/s) solo corre durante los latigazos. El resto solo afecta al escalador nuevo.

**Lo que se ve.** Al péndulo que ya había se le suma un muelle en los brazos. El golpe aleja el cuerpo de las manos hasta casi estirar los brazos, y lo devuelve. Las manos no se despegan: si el brazo no llega, se acerca el cuerpo.

| Clip | Fotogramas | Uso |
| --- | --- | --- |
| `BraceIdle` | 40, en ciclo | Encogido y pegado, en el aviso, entre tirones y cuando el terreno se mueve |
| `GripSlip` | 34 | Se le suelta la mano derecha y se vuelve a agarrar. La izquierda es su espejo |
| `ProneIdle` | 72, en ciclo | Tumbado sobre lo que mira hacia arriba, como el lomo |

**Medido con los clips del gólem** a tamaño 3. «Andando» y «Sacudida» se leen de los FBX; no está medido en Play.

| Dónde se agarra | Andando: tiempo aguantando | Andando: velocidad media |
| --- | --- | --- |
| Cadera y espalda | 12 a 14 % | 82 a 84 % |
| Pecho | 17 % | 65 % |
| Cabeza | 32 % | 54 % |
| Patas | 31 a 34 % | 50 a 53 % |

**En los documentos:** GDD 0.25 (4.1, 4.2, 4.4, 4.6 y 5.1) y ADR-036 del TDD, que revisa el ADR-020. Falta la prueba en red con 2 y 4 jugadores.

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
3. Elige **ANDES › Animación › Conectar clips**. Importa los 38 clips, crea o completa `Escalador.controller`, crea `AnimationTuning_Nuevo.asset` y `ClimbTuning_Nuevo.asset`, y se los pone a `ClimberNuevo.prefab`. Repítelo después de reexportar el modelo o un clip.
4. Después elige **ANDES › Animación › Crear escena de pruebas**. Crea `Sandbox_Animacion`, la añade a la lista de build y la deja abierta. Si ya existe, la abre sin cambiarla.
5. Dale a Play. Arranca sola como anfitrión.

| Zona, desde el punto de aparición | Qué hay |
| --- | --- |
| Delante | Pared de 8 m con esquina interior, voladizo de 25° y cornisa para coronar |
| Derecha | Rampas de 15°, 30° y 45°, y escaleras de 10, 20 y 30 cm |
| Izquierda | Caídas de 1 a 6 m y huecos de 2, 3 y 4 m |
| Detrás | Losa que se balancea y pared que se mueve |
| Detrás, a la izquierda | Pared que da tirones, con un lomo inclinado. Se añade con **ANDES › Animación › Añadir pared que da tirones** |
| Al fondo, a la izquierda | Tres caras por debajo, a 30°, 60° y 90° de la vertical. Se añaden con **ANDES › Animación › Añadir techos** |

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
| Mantener el salto en la pared y soltarlo hacia arriba y a los lados | Se encoge sin moverse de donde empezó, sale estirado y se vuelve a agarrar |
| Saltar hacia atrás desde la pared, y luego solo soltarse | Al saltar se da la vuelta y empuja con las piernas; al soltarse solo cae |
| Colgarse del voladizo | Pegado, con los pies puestos y los brazos algo más estirados que en la pared |
| Saltar y agarrarse a cada techo, quieto y corriendo | Se da la vuelta desde donde estaba, las manos llegan primero y luego los pies |
| Avanzar bajo el techo en las cuatro direcciones | Cuerpo pegado, brazos casi rectos y la cabeza siempre fuera |
| Agarrarse a los techos de 60° y 90° mirando hacia la cámara, de espaldas y de lado | La cabeza queda hacia donde miraba el personaje y la cámara no gira por su cuenta en el techo plano |
| Correr hacia la cámara, agarrarse al techo y no soltar la tecla | Sigue avanzando en la misma dirección. Al soltarla y pulsar W, avanza hacia la cabeza |
| Coronar la cornisa manteniendo W | Se cuelga del canto, empuja y sale andando sin pararse |
| Escalar hasta arriba de la pared con esquinas, que es escalable | Corona igual y se queda de pie, aunque sigas con el agarre pulsado |
| Correr contra bloques de 1 m, sin pulsar agarre | Se apoya y pasa por encima sin pararse |
| Saltar hacia un bloque de 2 m | Se sujeta al borde cerca del punto más alto y sube |
| Subir las escaleras y las rampas corriendo | No corona: sube como siempre |
| Coronar y soltar todo | Termina de erguirse arriba, quieto |
| Coronar y pulsar saltar a mitad | Salta en cuanto pisa |
| Soltarse tumbado sobre una losa o el lomo | Se levanta apoyando las manos |
| Soltarse del techo | Cae girando hasta quedar de pie, mirando hacia donde miraba |
| Soltar el stick a media brazada | El cuerpo para y la mano termina su paso |
| Saltar por la pared hacia arriba, a los lados y en diagonal | Se ve la curva y termina a la misma distancia que antes |
| Saltar de lado más allá del final de la pared | Cae en cuanto se acaba, sin pararse en el aire |
| Saltar hacia arriba cerca de una cima plana | Corona o cae de pie encima |
| Bajar con S, mantener saltar y soltarlo | Se para, se da la vuelta, espera agarrado de una mano mirando hacia fuera y sale de frente |
| Lo mismo con un toque | Termina el giro y salta |
| Saltar hacia atrás con otra pared enfrente | Se agarra a ella, de espaldas a la primera |
| Cargar hacia atrás y mover el stick a un lado | Vuelve a mirar a la pared y trepa |
| Cargar al máximo hacia arriba cerca del borde | Sube 2,5 m como mucho y no sale disparado |
| Agarrarse, soltarse, girar al techo y coronar, mirando la cámara | Acompaña sin saltos |
| Correr, frenar, cambiar de sentido y saltar corriendo | Va un poco detrás y llega sin rebotar |
| Escalar con otra pared muy cerca detrás | Se acerca poco a poco |
| Doblar la esquina y subir el voladizo | Las manos pasan de una cara a otra sin saltos |
| Pararse en rampas y escalones | Cada pie a su altura, con la cadera más baja |
| Arrancar, frenar y girar corriendo | El cuerpo se inclina y se endereza |
| Caer de 1 a 6 m | La cadera se hunde más cuanto mayor es la caída |
| Trepar en la pared que se mueve | Las manos no tiemblan y se avanza más despacio |
| Agarrarse a la pared que da tirones y mantener el stick hacia arriba | En el tirón aguanta con los brazos estirados; en el respiro avanza |
| Seguir ahí un minuto | A veces se le suelta una mano, baja un poco y se vuelve a agarrar |
| Agarrarse al lomo inclinado | Se tumba en vez de quedarse de pie contra él |
| Pedir la Sacudida del coloso con F7 | Tres latigazos con dos respiros. El HUD avisa cuándo trepar |

La sonda de la esquina superior izquierda mide el resbalón. El objetivo es menos de 1 cm en las manos y menos de 2 cm en los pies. Se reinicia con K.

## Dónde ajustar

El escalador nuevo usa `AnimationTuning_Nuevo.asset`, `ClimberVisualTuning_Nuevo.asset`, `ClimbTuning_Nuevo.asset`, `MovementTuning_Nuevo.asset` y `ClimberCapeTuning_NuevoForma.asset`, en `Assets/_Project/Tuning/`. El cuy sigue con los suyos. Se pueden cambiar durante Play.

| Si ves esto | Cambia |
| --- | --- |
| Brazadas demasiado cortas o frenéticas | `strideLength` |
| Manos demasiado altas, bajas o juntas | `handHeight`, `handSide` |
| La mano roza la pared al avanzar | `swingHeight` |
| El tirón al trepar es flojo o exagerado | `climbSurge` (0 = avance constante) |
| El salto en la pared se curva poco o mucho | `wallJumpArc`, en `ClimbTuning_Nuevo`. A 0, recto como antes |
| Se separa poco o mucho de la pared al saltar | `wallJumpBulge` |
| El salto en la pared va rápido o lento | `wallJumpSpeed` |
| El salto en la pared sube poco o mucho | `wallJumpMaxRise`. A 0, sin tope |
| El salto hacia atrás sube o se aleja poco o mucho | `backJumpUpSpeed`; `backJumpAwaySpeed` con un toque y `backJumpChargedAwaySpeed` cargado |
| Se da la vuelta rápido o lento | `backJumpTurnSeconds`. El clip está hecho para 0,35 |
| Quieres que siga trepando mientras carga un salto | Desactiva `chargeStays`; para el salto hacia atrás, `backJumpStays` |
| Se encoge poco o mucho al cargar el salto | `jumpChargeMaxDip`. Es el tope; `jumpChargeDip` solo cuenta si es menor |
| La cámara va muy pegada o muy atrás | `cameraFollowTime`, en `MovementTuning_Nuevo`: x en horizontal, y al subir y caer |
| La cámara da un tirón, o tarda, al agarrarse, soltarse o girar al techo | `cameraPoseTime` |
| Se queda demasiado lejos al correr o caer | `cameraMaxLag` |
| La distancia cambia mucho al correr hacia la cámara | `cameraDepthLag` (0 = no cambia) |
| La cámara recupera el encuadre muy deprisa | `cameraReturnTime`; el tope de giro es `cameraReturnSpeed` |
| Se adelanta de golpe al correr | `cameraLeadTime` |
| Una pared la acerca de golpe, o se ve el interior de la pared | `cameraPullIn` (más = más suave, pero atraviesa más rato) |
| Escala lento o rápido | `climbSpeed` en `ClimbTuning_Nuevo`; cambia `climbCostPerSecond` en la misma proporción |
| Quieres más o menos pausa entre brazadas | `climbRest` (0 = sin pausas) |
| Pie y mano se mueven a la vez | Sube `footDelay` |
| Todas las brazadas parecen iguales | Sube `holdVariation` |
| El pie resbala demasiado o muy poco | `slipMinSeconds`, `slipMaxSeconds` (máximo 0 = nunca) |
| Cuesta poco o mucho trepar en movimiento | `pullMinSpeed` en `ClimbTuning_Nuevo` (1 = no frena) |
| Tiene que aguantar demasiado o casi nunca | `pullHold` en `ClimbTuning_Nuevo`; más alto = aguanta menos |
| Tarda en volver a avanzar tras un tirón | Baja `pullFadeSeconds` |
| El respiro se queda corto o sobra | `shakeLullSeconds` en `ColossusTuning`; `lullClimbFactor` en `ClimbTuning_Nuevo` |
| Se le suelta la mano mucho o poco | `gripSlipChance`, `gripSlipCooldown` y `gripSlipDistance` (0 = nunca) |
| El cuerpo sale poco o muy despedido | `inertiaScale` para el balanceo; `armStretch` y `armInertia` para los brazos |
| Se balancea pegado a la pared | Sube `pullLift` |
| Sube solo a bordes demasiado altos, o a muy pocos | `ledgeMaxHeight`, en `ClimbTuning_Nuevo`. A 0, nunca corona corriendo ni saltando |
| Usa las manos en obstáculos muy bajos | `ledgeMinHeight` |
| Corona repisas demasiado inclinadas, o no lo hace | `ledgeMaxSlope` |
| Empieza a subir muy lejos o muy cerca de la cara | `ledgeLead` |
| Al saltar se sujeta demasiado pronto o tarde | `ledgeMaxRiseSpeed`; cayendo, `ledgeMaxFallSpeed` |
| Coronar va rápido o lento | `mantleSeconds`, en `ClimbTuning_Nuevo` |
| Levantarse va rápido o lento | `standUpSeconds`, en `ClimbTuning_Nuevo` |
| Se frena o se lanza al terminar de coronar | `mantleExitSpeed`, en `ClimbTuning_Nuevo` |
| La pose de techo entra pronto o tarde | `roofFromDegrees`, `roofToDegrees` |
| El giro al agarrarse a un techo es brusco o lento | `roofTurnSeconds` |
| El cuerpo cede poco o mucho al agarrarse a un techo | `roofCatchSag` |
| Brazos demasiado estirados o doblados bajo un techo | `roofStrideScale` y `roofHandHeight`; la distancia del cuerpo sale del clip |
| La cabeza roza el techo o se separa de más | `headRadius`, `hatRadius` |
| Rebota demasiado tras el golpe | Sube `armDamping` y `freeHangDamping` |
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

- La cuerda y las reacciones a golpes siguen con los clips de Mixamo.
- El pompón tiene hueso, pero todavía no se mueve solo.
- La palma conserva el giro del clip.
- Falta probarla en Multiplayer Play Mode con 2 y 4 jugadores.
