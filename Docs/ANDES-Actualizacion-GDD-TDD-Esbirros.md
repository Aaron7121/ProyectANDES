# ANDES. Esbirros del coloso

Actualización propuesta del GDD y del TDD. Corte del 22 de diciembre de 2026.

**Alcance del corte.** Trabajo local de `feat/esbirros` desde `c1ba0cc`. Los esbirros son minigólems del anfitrión que aparecen de forma progresiva durante Despertar y Caos. No agarran: empujan. El empuje no resta vida por sí mismo; la caída resultante aplica las reglas de vida existentes. Las cifras son las iniciales del prototipo y se ajustan en playtest.

## Qué actualizar en los documentos

| Destino | Cambio que debe quedar registrado | Secciones |
| --- | --- | --- |
| GDD, encuentro | Incorporar a los esbirros como amenaza del coloso y su calendario de aparición por número de jugadores. | [Aparición](#gdd-cuándo-aparecen-y-cuántos) |
| GDD, amenazas (5.1) | Añadir el aviso de 1,5 s, la zona válida, la esquiva, el empuje sin daño y la derrota. | [Reglas](#gdd-qué-hacen-y-cómo-se-leen) |
| TDD, red y arquitectura | Describir la autoridad del anfitrión, el estado replicado y la integración con `ClimberHit` y las cargas de puntos débiles. Revisar ADR-002. | [Red](#tdd-autoridad-y-estado-replicado) |
| TDD, integración | Registrar los cambios en `GroundImpact`, `WeakPoints`, `ClimberLife` y `ClimberMotor`. | [Integración](#tdd-integración-con-el-coloso-y-el-jugador) |
| TDD, presentación | Anotar el modelo del jefe reutilizado a 1,8 m, su tinte, los clips `Golem@*` y el anillo de aviso. | [Presentación](#tdd-presentación-y-pendientes) |
| TDD, verificación | Anotar pruebas, riesgos y archivos afectados. | [Pruebas](#tdd-validación-y-decisiones-pendientes) y [Archivos](#anexo-archivos-afectados-por-la-implementación) |

## GDD. Cuándo aparecen y cuántos

Los esbirros solo actúan en Despertar y Caos. Al volver a Calma, al resolverse el encuentro o al reiniciar desaparecen y el calendario se limpia. Cada puesto se libera una sola vez por encuentro; un esbirro derrotado no vuelve hasta el siguiente reinicio.

| Puesto | Condición de aparición | 4 jugadores | 3 jugadores | 2 jugadores |
| --- | --- | :---: | :---: | :---: |
| Tierra #1 | Inicio de Despertar | Sí | Sí | Sí |
| Cuerpo #1 | Primer agarre o escalada al coloso | Sí | Sí | Sí |
| Tierra #2 | Primer punto débil completado | Sí | No | No |
| Cuerpo #2 | Segundo punto débil completado | Sí | Sí | No |

Los puntos débiles se cuentan cuando completan su carga por primera vez, aunque después venza su ventana de sincronía. Si el cupo no permite liberar un puesto cuando llega su condición, el puesto queda omitido para el resto del encuentro y no se recupera si después entran más jugadores.

## Sandbox. Probar grupos y reapariciones

En [MinionTuning.asset](../Assets/_Project/Tuning/MinionTuning.asset), abre **Spawn Settings · Pruebas de esbirros**. En el Editor o en la escena `Sandbox_Colossus`, activa **Sandbox Spawns** para probar grupos al despertar, incluso con un único anfitrión. Desactívalo para recuperar el calendario del GDD. Cambiar de calendario reinicia los puestos.

| Campo | Inicial | Efecto |
| --- | ---: | --- |
| Ground Minion Count / Body Minion Count | 3 / 2 | Cantidades de tierra y del cuerpo. Cero desactiva el tipo correspondiente. |
| Spawn All On Awake | Sí | Todos emergen a la vez al entrar en Despertar o directamente en Caos. |
| Spawn Interval | 2 s | Con la opción anterior apagada, separa las primeras apariciones. Primero salen los de tierra y luego los del cuerpo. |
| Spawn Separation | 3 m | Separación mínima prevista en el círculo inicial de tierra y distancia lateral entre puestos de un mismo apoyo. |
| Respawn Enabled / Respawn Seconds | Sí / 15 s | Cada puesto derrotado cuenta su propia espera desde el fin de la caída. Después vuelve a emerger con el aviso completo. |
| Max Active Minions | 6 | Tope conjunto ajustable hasta 12. Si se supera el tope, se reparte entre ambos tipos según las cantidades solicitadas. |
| Scale With Players | No | Si se activa, el anfitrión multiplica las cantidades por el número de jugadores antes de aplicar el tope. |

Para probar solo cinco rodadas simultáneas, usa cinco de tierra, cero del cuerpo y un tope de al menos cinco. Un tropiezo es una recuperación y conserva el puesto. La Sacudida y los golpes dirigidos del jefe sí pueden derrotar esbirros. Los del cuerpo esperan a que termine la Sacudida para reaparecer. Calma y Resolución cancelan todos los temporizadores.

## GDD. Qué hacen y cómo se leen

### Esbirro de tierra

Camina por el suelo del mundo y persigue al escalador consciente que esté en tierra y no sobre el coloso. No puede atacar a quien está agarrado, de pie sobre el cuerpo o incapacitado.

Al llegar al alcance se detiene y fija el rumbo. Durante al menos 1,5 s dibuja en el suelo el recorrido completo con los extremos redondeados. El esbirro se recoge y rueda en línea recta. Si alcanza al escalador al que apuntó, lo empuja una sola vez en la dirección anunciada, sin daño directo, y recarga. Se puede salir lateralmente de la zona, saltar durante el contacto o subir al coloso. Si falla, tropieza durante 4 s.

Un golpe dirigido del coloso (golpe frontal o masivo, no un paso ni una pisada) entierra al esbirro si cae dentro del núcleo del impacto más un margen de 0,8 m. La Sacudida no afecta a los esbirros de tierra.

### Esbirro del cuerpo

Vive sobre el lomo, el cuello o la cabeza del coloso y nunca ataca en las patas. Solo persigue a escaladores conscientes agarrados a esas zonas. Acompaña el movimiento del coloso y se acerca a 2 m/s.

A 2 m o menos del objetivo se detiene, adopta la pose de alerta y muestra el mismo anillo durante al menos 1,5 s. Si al vencer el aviso el objetivo sigue agarrado a una zona permitida y dentro del alcance más el margen, lo desengancha con un empuje hacia fuera y hacia arriba, interrumpe su carga de punto débil —el anfitrión registra el corte con el bloqueo «un esbirro te empujó»— y le impide volver a agarrarse durante 0,6 s. El empuje no hace daño; si la caída supera la altura segura, se aplican las reglas de caída de `LifeTuning`. Si el objetivo se suelta, se aparta a otra zona o queda incapacitado, el esbirro falla y resbala fuera del coloso.

La Sacudida derrota a todos los esbirros del cuerpo que sigan activos, incluidos los que están en aviso. El esbirro del cuerpo ignora a los jugadores en el suelo.

### Valores iniciales de `MinionTuning.asset`

| Grupo | Ajuste | Valor |
| --- | --- | ---: |
| Aparición | Aviso de aparición (`emergeSeconds`) | 1,5 s |
| Aparición | Distancia de aparición en tierra | 8 m |
| Aparición | Altura sobre el apoyo del cuerpo | 0,35 m |
| Tierra | Velocidad / alcance | 5 m/s / 2,2 m |
| Tierra | Aviso / margen de esquiva | 1,5 s / 1,2 m |
| Tierra | Velocidad de rodada / radio visual / tiempo de recogida | 7 m/s / 0,74 m / 0,38 s |
| Tierra | Altura de sondeo al aparecer / desnivel por paso / pendiente máxima | 5 m / 0,55 m / 48° |
| Tierra | Empuje / recarga / recuperación | 9 m/s / 4 s / 1 s |
| Tierra | Tropiezo tras fallar | 4 s |
| Cuerpo | Velocidad / alcance | 2 m/s / 2 m |
| Cuerpo | Aviso / margen de esquiva | 1,5 s / 1 m |
| Cuerpo | Empuje horizontal / vertical | 6 m/s / 3 m/s |
| Cuerpo | Bloqueo de reagarre / recarga / recuperación | 0,6 s / 4 s / 1 s |
| Derrota | Duración visual de la caída | 1,5 s |
| Derrota | Fuerza mínima de golpe dirigido | 0,8 |
| Derrota | Margen sobre el núcleo del impacto | 0,8 m |

Los pasos tienen fuerza 0,35, las pisadas 0,65 y el golpe frontal 1; el umbral de 0,8 deja fuera pasos y pisadas. Todos los esbirros miden 1,8 m, igual que el escalador, y reutilizan el modelo y los clips del gólem del jefe. El de tierra lleva piedra terrosa y musgo verde; el del cuerpo, basalto frío y liquen gris azulado. El anillo de aviso es naranja.

## TDD. Autoridad y estado replicado

**ADR-002.** El anfitrión es dueño de la simulación de los esbirros: decide apariciones, objetivos, avisos, empujes y derrotas. Cada cliente solo dibuja las poses locales a partir del estado replicado; no se replican huesos ni física de los esbirros.

`MinionDirector` es un `NetworkBehaviour` en la raíz de `Colossus.prefab`, con orden de ejecución posterior a `ColossusBody` y `WeakPoints`. Publica una `NetworkList<MinionSnapshot>` de cuatro puestos para el GDD o doce para pruebas. Cada instantánea lleva tipo, fase, posición de mundo, rumbo, distancia de marcha, marcas de tiempo `Since` y `Until` en reloj del servidor, objetivo y variante. Los clientes crean el visual al activarse cada puesto y lo reutilizan al reaparecer.

Cada frame, el anfitrión:

1. Lee la fase del coloso con `ColossusStates.PhaseAt`. Fuera de Despertar y Caos llama a `ResetEncounter` y publica puestos vacíos.
2. Detecta el primer agarre consultando `ClimberRegistry` y comprueba los puntos débiles ya activos.
3. Avanza `MinionRoster` en el calendario del GDD. En pruebas usa `StepSandbox` para calcular cupos y tiempos sin exigir agarres o puntos débiles.
4. Mueve a los esbirros, resuelve avisos y golpes, y detecta la Sacudida y los `GroundImpact` dirigidos.
5. Publica solo los puestos que cambiaron.

Las reglas puras viven en `MinionRules` y el calendario en `MinionRoster`; ambos se prueban en EditMode sin red ni escena. La Sala de pruebas de PlayMode no necesita servidor adicional para la lógica de reglas.

## TDD. Integración con el coloso y el jugador

| Responsable | Cambio |
| --- | --- |
| `GroundImpact.ClimberHit` | Añade `Detach` y `RegrabBlock` con valores por defecto falsos o cero, de modo que los impactos existentes no cambian. |
| `ClimberLife.PushRpc` | Recibe también si debe desenganchar y el bloqueo de reagarre. Si `detach` es verdadero llama a `ApplyDetachPush`; si no, conserva `ApplyImpact`. El daño sigue siendo cero para los esbirros. |
| `ClimberMotor.ApplyDetachPush` | Suelta el agarre, endereza al escalador, pasa a caída, hereda la velocidad de la base, aplica el empuje y la velocidad vertical y fija `regrabAt` para impedir el reagarre. |
| `WeakPointHost.Interrupt` y `WeakPoints.ServerInterruptCharge` | Retiran la petición en carga de un cliente y la registran con `WeakPointBlock.Pushed`, cuyo texto es «un esbirro te empujó». Si no había carga, se comportan como `Release`. |
| `MinionDirector` | Publica `ClimberHit` con `Detach` para el cuerpo y sin `Detach` para tierra. Llama a `ServerInterruptCharge` tras conectar el empuje del cuerpo. Se suscribe a `GroundImpact` para enterrar esbirros de tierra. |

`ANDES.Encounter` no referencia `ANDES.Player`: la comunicación con el escalador se hace por `EventBus` y los contratos de `Core`. Los jugadores remotos se consultan con `IClimberView` e `IImpactTarget`, usando la última muestra replicada.

## TDD. Presentación y pendientes

`MinionVisual` instancia en local el mismo modelo del jefe (`Golem.fbx`, material `Golem.mat`, sin plataformas `Descanso_*` ni colisionadores, en capa ignorada por rayos), lo escala a 1,8 m y lo tiñe con `MaterialPropertyBlock`: piedra terrosa y musgo verde para tierra, basalto frío y liquen gris azulado para el cuerpo. La distinción entre tipos es por tinte, no por una malla nueva; `Golem.fbx` no trae los ojos como submalla aparte. Comparte malla, material y clips sin modificarlos.

Cada esbirro tiene su `Animator` en `Esqueleto` y un `PlayableGraph` manual. Conserva `Despertar` al emerger, `Caminar` en persecución, `Ataque1` al empujar desde el cuerpo y `Sacudida` al caer. El anfitrión acumula en `MinionSnapshot.WalkMeters` la distancia de marcha sin el arrastre del coloso. El ciclo se detiene al parar. La altura se obtiene de la malla en reposo y las plantas se apoyan con los vértices de las cinco patas transformados por sus huesos. El anfitrión vuelve a sondear el terreno al avanzar.

**Rodada en tierra, 22 de diciembre de 2026.** Excepción autorizada a ADR-004 para esta animación por código en Unity. La pose parte de `Alerta`. La recogida empieza al final del aviso, la fase `Rolling` gira el modelo alrededor del centro y la salida completa la vuelta antes de recuperar el apoyo. Cada máquina calcula el giro con el reloj del servidor. El anfitrión barre el segmento recorrido en cada actualización con radio `groundDodgeMargin`, valida el objetivo y limita el empuje a uno por ataque. El tipo de fase y la distancia de marcha requieren la misma versión en todos los pares.

`MinionAura` mantiene humo local y emite destellos en espacio de mundo por metro de avance. El núcleo de la bola usa el mismo giro que el modelo. `MinionTuning` controla la silueta, el tamaño, las duraciones y la densidad. El jefe usa `OndaColoso` para dibujar cuatro filos azules y una cruz dentro del frente circular de la onda y de su eco. El borde sigue el radio de contacto de `GroundImpact.FrontAt`. El dibujo interior es decorativo.

**Pendiente.** Falta validar en Multiplayer Play Mode con 2 y 4 jugadores la coincidencia de avisos, empujes, bloqueos de reagarre e interrupciones de carga, como exige la guía para código de red, y comprobar visualmente el tamaño, la orientación y el tinte de los esbirros frente al jefe en `Sandbox_Colossus`.

## TDD. Validación y decisiones pendientes

Las pruebas del 22 de diciembre se ejecutaron en una copia local con Unity 6000.3.28f1 por lotes. Incluyen el cambio local previo de posición inicial en `Climber.prefab`, que queda fuera de los cambios de los esbirros. Los resultados de cámara corresponden a esa copia.

| Conjunto | Pasaron | Cobertura relevante para esta rama |
| --- | ---: | --- |
| `EditMode` | 793/793 | Incluye los cupos fijos y por jugador, intervalos, tiempos de reaparición, separación, barrido horizontal, esquiva lateral, distancia de marcha y recursos visuales. |
| `PlayMode` | 12/12 | Anfitrión local, aparición simultánea de cinco esbirros, reaparición individual, cambios de cantidad en Play, apoyo de las patas, rodada, esquiva, impactos del jefe, cámara y victoria. |

Las dos pruebas de rodada y la de aparición activan `MinionDirector` con `SpawnHost(enableMinions: true)`, una copia de los ajustes y un objetivo simulado. Las demás pruebas de anfitrión lo dejan desactivado para aislar al coloso y los puntos débiles.

### Comprobación manual pendiente en Multiplayer Play Mode

Con 2 y 4 jugadores, prueba primero **Sandbox Spawns** con cantidades fijas. Comprueba en todos los clientes el mismo grupo, el retorno individual de cada derrotado, la entrada tardía y el reinicio. Después desactiva **Sandbox Spawns** para comprobar el calendario siguiente.

Con 4 jugadores: despertar el coloso y ver salir a tierra #1; agarrarse y ver salir a cuerpo #1; completar un punto y ver tierra #2; completar el segundo y ver cuerpo #2. Con 3 jugadores no debe aparecer tierra #2 y con 2 no deben aparecer los segundos esbirros. En todos los casos, comprobar que el aviso dura al menos 1,5 s, que el empuje de tierra solo desplaza, que el del cuerpo desengancha y corta una carga, que la Sacudida retira a los del cuerpo, que un golpe frontal entierra a los de tierra y que un paso o pisada no lo hace. Repetir con 2 jugadores y con un cliente que entre tarde.

### Decisiones pendientes

**ADR-002.** Registrar los esbirros como estado propio del anfitrión, sin autoridad distribuida y con simulación visual local en clientes. El estado usa posiciones de mundo y horas del servidor; conviene revisar si en el futuro los del cuerpo deben replicarse en espacio local de la pelvis para giros grandes.

**Red.** Queda por validar con 2 y 4 jugadores la coincidencia de avisos, empujes, bloqueos e interrupciones. La prueba en lotes no sustituye esa validación.

## Anexo. Archivos afectados por la implementación

Las rutas de código y pruebas parten de `Assets/_Project`. Los archivos de código se identifican por su nombre sin la extensión `.cs`. Los archivos nuevos de Unity incluyen sus metadatos `.meta`.

### Código nuevo

| Módulo | Archivos y responsabilidad |
| --- | --- |
| Scripts/Encounter | [`MinionTuning`](../Assets/_Project/Scripts/Encounter/MinionTuning.cs) define los ajustes. [`MinionState`](../Assets/_Project/Scripts/Encounter/MinionState.cs) contiene tipos, puestos y `MinionSnapshot`. [`MinionRules`](../Assets/_Project/Scripts/Encounter/MinionRules.cs) reúne cupos, zonas, objetivos, alcance y umbrales. [`MinionRoster`](../Assets/_Project/Scripts/Encounter/MinionRoster.cs) libera cada puesto una sola vez. |
| Scripts/Encounter | [`MinionDirector`](../Assets/_Project/Scripts/Encounter/MinionDirector.cs) simula en el anfitrión, replica la lista y coordina empujes, derrotas y presentación. [`MinionVisual`](../Assets/_Project/Scripts/Encounter/MinionVisual.cs) instancia el modelo y los clips del jefe con su tinte y el anillo de aviso. |

### Archivos ampliados

| Módulo | Cambios |
| --- | --- |
| Core | [`GroundImpact`](../Assets/_Project/Scripts/Core/GroundImpact.cs): `ClimberHit` incorpora `Detach` y `RegrabBlock`. |
| Encounter | [`WeakPointState`](../Assets/_Project/Scripts/Encounter/WeakPointState.cs) añade `WeakPointBlock.Pushed`; [`WeakPointRules`](../Assets/_Project/Scripts/Encounter/WeakPointRules.cs) lo describe; [`WeakPointHost`](../Assets/_Project/Scripts/Encounter/WeakPointHost.cs) incorpora `Interrupt`; [`WeakPoints`](../Assets/_Project/Scripts/Encounter/WeakPoints.cs) incorpora `ServerInterruptCharge`. |
| Player | [`ClimberLife`](../Assets/_Project/Scripts/Player/ClimberLife.cs) amplía `PushRpc` con `detach` y `regrabBlock`; [`ClimberMotor`](../Assets/_Project/Scripts/Player/ClimberMotor.cs) añade `ApplyDetachPush`. |
| Prefab y tuning | Se añade `MinionDirector` a [`Colossus.prefab`](../Assets/_Project/Prefabs/Colossus/Colossus.prefab) y se crea [`MinionTuning.asset`](../Assets/_Project/Tuning/MinionTuning.asset). |

### Pruebas nuevas y adaptadas

En Tests/EditMode se añadió [`MinionTests`](../Assets/_Project/Tests/EditMode/MinionTests.cs). En Tests/PlayMode se ajustó [`VictoryTests`](../Assets/_Project/Tests/PlayMode/VictoryTests.cs) y se añadieron los casos de contacto y esquiva en [`VictoryTests.Impacts`](../Assets/_Project/Tests/PlayMode/VictoryTests.Impacts.cs).
