# ANDES. Persecución e impactos del coloso

Actualización propuesta del GDD y del TDD. Corte del 14 de diciembre de 2026.

**Alcance del corte.** Trabajo local de `feat/coloso-ataques-impactos` desde su creación en `6e497ba`. Se excluyen los cambios heredados y las ediciones independientes de arte, escena y ajustes generales. Los valores de diseño son los del prototipo.

En Caos, el gólem puede detectar al escalador, seguirlo por la arena y golpear el suelo delante de él. Cada huella anuncia dónde caerá la pata y hasta dónde llegará la onda. El jugador puede salir del área, saltar la onda o aprovechar la recuperación para trepar.

## Qué actualizar en los documentos

| Destino | Cambio que debe quedar registrado | Secciones |
| --- | --- | --- |
| GDD, encuentro | Sustituir la ruta fija en Caos por detección, búsqueda, persecución y ataque. | [Encuentro](#gdd-cómo-cambia-el-encuentro) |
| GDD, amenazas (5.1) y vida | Incorporar la lectura de la huella, el daño, el empuje y la protección sobre el cuerpo. | [Impactos](#gdd-cómo-leer-y-esquivar-un-impacto) |
| TDD, IA y red | Describir las decisiones del anfitrión, los tramos y la resolución del daño. Revisar ADR-017. | [IA](#tdd-percepción-y-planificación-en-caos) y [Red](#tdd-autoridad-sincronización-y-daño) |
| TDD, animación y efectos | Registrar los apoyos del FBX, la autoría de ataques y los efectos locales. | [Animación](#tdd-animación-y-respuesta-sensorial) |
| TDD, verificación | Anotar pruebas, riesgos y archivos afectados. | [Pruebas](#tdd-validación-y-decisiones-pendientes) y [Archivos](#anexo-archivos-afectados-por-la-implementación) |

## GDD. Cómo cambia el encuentro

Calma y Despertar conservan sus reglas. En Caos, el gólem patrulla mientras no detecta a nadie. Al reconocer una presencia, orienta el cuello y la cabeza, hace una pausa de alerta y después gira o avanza. Si el objetivo está demasiado cerca, puede retroceder para colocar la pata frontal.

Cuando el gólem deja de detectar a su objetivo, busca la última posición conocida durante un máximo de cinco segundos. Si pierde la pista, vuelve a patrullar. Un compañero puede distraerlo y abrir una oportunidad para subir.

El gólem deja de perseguir al terminar el encuentro. En Resolución conserva la posición y el rumbo alcanzados. Al reiniciar, olvida los objetivos y cancela los avisos.

## GDD. Cómo leer y esquivar un impacto

Cada amenaza debe avisarse con al menos 1,5 s de antelación. El aviso aparece en el lugar previsto del contacto. El círculo continuo delimita la huella y la línea discontinua marca el alcance de la onda. Un tercer anillo se contrae hasta coincidir con la huella al caer la pata. La forma y el movimiento comunican el peligro incluso sin sonido ni distinción de colores.

### Reglas de daño y empuje

El contacto directo daña incluso durante el salto. Fuera de la huella, solo reciben la onda quienes están en el suelo. El daño y el empuje disminuyen linealmente hasta desaparecer en el borde exterior. Cada contacto se resuelve una sola vez.

| Impacto | Núcleo (m) | Exterior (m) | Daño directo | Daño de onda máx. | Empuje inicial (m/s) |
| --- | ---: | ---: | ---: | ---: | ---: |
| Paso normal | 1,8 | 4 | 20 | 8 | 5 |
| Pisotón dirigido | 2 | 6 | 35 | 15 | 8 |
| Golpe frontal | 3 | 10 | 55 | 30 | 12 |
| Golpe masivo | 4 | 14 | 75 | 40 | 15 |

Los dos radios se miden desde el centro del apoyo. Los daños se expresan en puntos sobre una vida de referencia de 100. El empuje indica velocidad inicial, no distancia.

**Ejemplo de juego.** En el golpe frontal, a 6,5 m del centro, queda la mitad de la onda. Un escalador en tierra pierde 15 de vida y recibe un empuje de 6 m/s. Si está en el aire, esquiva la onda. A 2 m del centro recibe los 55 puntos del contacto directo aunque salte.

### Ritmo y oportunidad de respuesta

Los pasos avisan con 1,9 s de antelación. El pisotón dirigido refuerza un apoyo previsto cerca del objetivo. El golpe frontal usa `Ataque1` con 2,8 s de preparación y 2,7 s de recuperación. El gólem mantiene el rumbo del golpe, de modo que el escalador puede esquivarlo y acercarse durante la pausa.

El golpe masivo amplía el área y el daño del frontal cuando la agresividad llega al 95 %. Después de recibir un impacto, el jugador tiene 0,8 s de protección frente a nuevos impactos del suelo. Al agotarse la vida, reaparece con la vida llena. El golpe no suma una caída por sí mismo.

**Escalada.** Agarrarse al gólem o estar de pie sobre él protege del daño y del empuje. Se mantiene la respuesta sensorial. La Sacudida conserva el riesgo para el agarre.

## TDD. Percepción y planificación en Caos

`ColossusAgent` conserva las decisiones de Despertar y Sacudida. En Caos, `HuntPerception` evalúa a los escaladores y `HuntPlanner` convierte el objetivo en un tramo de alerta, giro, marcha, espera o ataque. El rótulo de depuración muestra el modo, el identificador del objetivo y la acción actual.

### Selección del objetivo en EncounterTuning.hunt

| Criterio | Regla del anfitrión |
| --- | --- |
| Visión | El alcance aumenta de 52 a 85 m. El cono horizontal abarca 75° a cada lado del rumbo. Un rayo desde la cabeza comprueba si hay obstáculos. |
| Proximidad | A 23 m o menos puede detectar al jugador detrás o tras una pared. Un obstáculo impide ordenar un ataque dirigido. |
| Prioridad | Se excluyen incapacitados y ocupantes del cuerpo. Gana la menor distancia ajustada, con 8 m de ventaja por camino despejado y 5 m por continuidad. En empate gana el identificador menor. |
| Atención | Si sigue detectándolo, mantiene el objetivo al menos 3 s. Tras 12 s de persecución, otro candidato que lleve tiempo sin ser perseguido puede obtener 9 m de ventaja. |
| Búsqueda | Durante 5 s conserva el último punto conocido sin ordenar ataques dirigidos. Si el objetivo se desconecta, cae incapacitado o sube al cuerpo, lo descarta. |
| Patrulla | La semilla fija el rumbo inicial. Elige destinos a 32 m del origen y cambia de destino al acercarse a 4 m o al pasar 26 s. |

### Agresividad y desplazamiento

La agresividad se limita al intervalo de 0 a 1. Se divide el número de puntos débiles distintos activados entre el total de puntos menos uno, con divisor mínimo de uno. Se suman 0,08 por ocupante y 0,12 por punto en carga. Los puntos activados cuentan hasta el reinicio, aunque venza la sincronía.

La patrulla avanza a 0,85 m/s. La persecución pasa de 1,3 a 1,5 m/s y el enfriamiento de ataque baja de 4 a 2 s. El retroceso usa 0,75 m/s. El giro nominal pasa de 6 a 2°/s con escaladores agarrados, sujeto al límite angular del cuerpo.

El planificador reserva 23 m de margen en una arena circular de 110 m de radio. Sondea alternativas de rumbo con cajas de colisión. La evasión es local y puede atascarse en esquinas cóncavas. La distancia de parada depende del apoyo frontal y admite 1 m de margen.

## TDD. Autoridad, sincronización y daño

**ADR-002.** El anfitrión decide el recorrido y los impactos. Los clientes reconstruyen la pose y los avisos con el reloj del servidor. El dueño del escalador aplica el desplazamiento local. El anfitrión escribe la vida. El escalador conserva su movimiento relativo a la superficie de escalada.

### Tramos de movimiento y ataques

`ColossusBody` alterna dos variables de red de tipo `HuntSegment`. Cada tramo incluye secuencia, acción, inicio, duración, origen y destino locales, rumbo y giro, distancia de marcha, mirada y variante de ataque. Se conserva el tramo que está en curso mientras se programa el siguiente. Los huesos se animan localmente.

Con los valores iniciales, el horizonte es de 2,35 s, suma de 1,9 s de aviso y 0,45 s de anticipación. Un tramo de marcha dura 2,8 s. La alerta dura al menos ese horizonte. Se reserva un margen de 0,5 s antes de la Sacudida y se rechaza una nueva Sacudida mientras queda un ataque comprometido.

### Del aviso a la pérdida de vida

| Responsable | Secuencia de resolución |
| --- | --- |
| `ImpactTimeline` | Calcula los contactos por fase y distancia. Publica `GroundImpact` con origen, identificador, posición, radios, intensidad y etapa `Warn`, `Hit` o `Cancel`. Consume cada contacto una vez. |
| Anfitrión | Exige al menos 1,5 s de aviso y de presencia registrada del objetivo. Si falta margen, conserva el efecto y omite el daño. La comprobación usa el reloj del servidor y no confirma la recepción del aviso en cada cliente. |
| `ImpactRules` | Usa `IImpactTarget` para consultar centro, suelo y base. Descarta incapacitados, ocupantes y diferencias de altura superiores a 3,5 m. Resuelve la distancia horizontal y publica `ClimberHit`. |
| `ClimberLife` | Aplica el daño una vez. Si sobrevive, envía `PushRpc` solo al dueño. Un golpe mortal activa la reaparición existente. Los RPC de empuje, reaparición y reinicio solo pueden partir del servidor. |
| `ClimberMotor` | Descarta empujes antiguos tras teletransporte o agarre. Integra la velocidad horizontal hasta cero en 0,42 s con `CharacterController`. Prevalece el golpe más fuerte. |

`ClimberSync.View` consulta la última muestra replicada para jugadores remotos. La interpolación visual puede diferir de esa muestra. Reiniciar limpia los planes, los avisos y las protecciones temporales.

## TDD. Animación y respuesta sensorial

`ColossusClips` mezcla los clips en un `PlayableGraph` de evaluación manual. La animación se reproduce sin desplazamiento de raíz. La distancia determina la fase de marcha. La mirada se reparte entre cuello y cabeza, con un 45 % en el cuello, hasta 42° de giro y 30° hacia abajo. La transición dura 1,2 s y se atenúa durante la Sacudida.

### Apoyos calibrados en ColossusTuning.combat

| Clip | Hueso de apoyo | Fase | X (m) | Z (m) |
| --- | --- | ---: | ---: | ---: |
| Caminar | `FrontLeftLower` | 95 % | 6,32 | 2,28 |
| Caminar | `FrontRightLower` | 15 % | −6,08 | 2,54 |
| Caminar | `HindLeftLower` | 35 % | 3,12 | −4,26 |
| Caminar | `HindRightLower` | 75 % | −2,74 | −4,06 |
| Caminar | `FrontCenterLower` | 55 % | −0,06 | 5,48 |
| `Ataque1` | `FrontCenterLower` | 58 % | 0,17 | 5,08 |

Los centros se expresan en el espacio local de la raíz a tamaño 1. Se transforman con la escala del modelo, actualmente 3, y el rumbo previsto al contacto. Los radios se mantienen en metros de juego.

Para añadir un golpe se registra su clip, apoyo, preparación, recuperación y perfil en `attacks`. Se usa el primer ataque válido cuyo centro alcance al objetivo dentro del 85 % del radio. `Ataque1` sirve de respaldo. Conviene recalibrar los apoyos con `GolemContactTests` tras cada reexportación.

**Animación pendiente.** Quedan disponibles las entradas `alertClip`, `leftTurnClip` y `rightTurnClip`. Alerta debe expresar el reconocimiento del jugador. `GiroIzquierda` y `GiroDerecha` necesitan un ciclo de apoyos propio en `leftTurnFeet` y `rightTurnFeet`. Los tres clips son opcionales y están pendientes de autoría manual.

### Efectos locales y accesibilidad

`ColossusImpactFx` reutiliza efectos y ajusta la marca a la superficie. `ImpactMedia` genera los anillos, el sonido grave, polvo, piedras y suelo agrietado. El relieve visual sube hasta 0,55 m en 0,16 s y se disipa en 5 s. Las colisiones del terreno se conservan.

Los pasos, los pisotones dirigidos y los golpes frontales usan intensidades de 0,35, 0,65 y 1, respectivamente. El golpe masivo mantiene la intensidad del frontal. El perfil de efectos precarga cuatro instancias y permite hasta 48 partículas de polvo y 22 fragmentos por impacto con los valores iniciales.

La cámara y el mando responden hasta 55 m con atenuación cuadrática. Al estar agarrado se aplica el 45 % de intensidad. Cinemachine usa un impulso de hasta 0,16 m durante 0,38 s. En `ControlPreferences`, `cameraShake` y `gamepadRumble` se ajustan por separado. Un valor de cero desactiva el temblor o la vibración correspondiente.

## TDD. Validación y decisiones pendientes

Las pruebas se ejecutaron en Unity 6000.3.28f1 en modo por lotes, sin gráficos. La validación final de juego utilizó un anfitrión local, una instancia del editor y ningún cliente adicional. Las cifras incluyen las pruebas que ya existían en el proyecto.

| Conjunto | Pasaron | Cobertura relevante para esta rama |
| --- | ---: | --- |
| `EditMode` | 699/699 | Visión, memoria, cambios de objetivo, patrulla, presión de puntos débiles, contactos de marcha, posición del apoyo, límites de tiempo, empuje y atenuación. |
| `PlayMode` | 4/4 | Persecución y Resolución, aviso y golpe frontal, daño y empuje sobre el prefab real, victoria por simultaneidad. Los escenarios de salto y agarre usan objetivos simulados. |

Registros locales de la ejecución de referencia en `Logs/AndesEditValidation.xml` y `Logs/AndesSingleValidation.xml`. El resultado de una instancia deja abierta la validación de red.

### Comprobación manual en Sandbox_Colossus

Iniciar como anfitrión. Acercarse a la cabeza o pulsar F5 y esperar hasta Caos. Cambiar de dirección para comprobar la mirada y la persecución. Situarse a unos 15–21 m del centro del cuerpo, delante de la pata central, para provocar `Ataque1`.

Comparar el centro de la huella, la onda en tierra y la onda durante un salto. Después, subir al cuerpo y verificar que el golpe se siente sin consumir vida ni soltar el agarre. Repetir con temblor y vibración en cero para comprobar que se conserva la lectura del aviso.

### Pendientes para el cierre técnico

**ADR-017.** Documentar la ampliación del circuito fijo al seguimiento por tramos durante Caos. El modo de prueba `Walk` mantiene el circuito y solo genera efectos. Para comparar con el recorrido anterior se puede desactivar `combat.enabled` antes de iniciar Play.

**Red.** Queda por validar con 2 y 4 jugadores la coincidencia de avisos, las incorporaciones tardías, los saltos y los empujes remotos. La configuración final dejó desactivados los jugadores virtuales.

**Diagnóstico.** Revisar en pantalla la coincidencia entre suela y aviso, el relieve y el temblor. El banco registró 4,80 m/s en `FrontCenterUpper` durante Despertar frente al tope de 1,50 m/s. Unity también registró una excepción de `ScenarioConfig` al entrar en Play Mode. Ambos hallazgos siguen abiertos.

## Anexo. Archivos afectados por la implementación

Las rutas de código y pruebas parten de Assets/_Project. Los archivos de código se identifican por su nombre sin la extensión .cs. Los archivos nuevos de Unity incluyen sus metadatos .meta.

### Código nuevo

| Módulo | Archivos y responsabilidad |
| --- | --- |
| Scripts/Core | [`GroundImpact`](../Assets/_Project/Scripts/Core/GroundImpact.cs) define el contrato IImpactTarget y los mensajes [`GroundImpact`](../Assets/_Project/Scripts/Core/GroundImpact.cs) y ClimberHit. |
| Scripts/Encounter/AI | [`HuntPerception`](../Assets/_Project/Scripts/Encounter/AI/HuntPerception.cs) elige el objetivo. [`HuntPlanner`](../Assets/_Project/Scripts/Encounter/AI/HuntPlanner.cs) decide el siguiente tramo y compromete los ataques. |
| Scripts/Colossus | [`CombatSettings`](../Assets/_Project/Scripts/Colossus/CombatSettings.cs) define los perfiles. [`HuntSegment`](../Assets/_Project/Scripts/Colossus/HuntSegment.cs) describe la acción. [`ColossusBody.Hunt`](../Assets/_Project/Scripts/Colossus/ColossusBody.Hunt.cs) replica y programa. [`ImpactTimeline`](../Assets/_Project/Scripts/Colossus/ImpactTimeline.cs) resuelve los contactos. [`ColossusImpactFx`](../Assets/_Project/Scripts/Colossus/ColossusImpactFx.cs) e [`ImpactMedia`](../Assets/_Project/Scripts/Colossus/ImpactMedia.cs) presentan los efectos. |
| Scripts/Player | [`ImpactPush`](../Assets/_Project/Scripts/Player/ImpactPush.cs) integra el impulso horizontal independiente de la entrada. |

### Archivos ampliados

| Módulo | Cambios |
| --- | --- |
| Colossus | [`ColossusBody`](../Assets/_Project/Scripts/Colossus/ColossusBody.cs) integra la persecución y calcula los límites de MeshCollider desde la malla local. [`ColossusClips`](../Assets/_Project/Scripts/Colossus/ColossusClips.cs) mezcla la animación. [`ColossusStates`](../Assets/_Project/Scripts/Colossus/ColossusStates.cs) excluye Walk del reinicio. [`ColossusTuning`](../Assets/_Project/Scripts/Colossus/ColossusTuning.cs) incorpora combat. |
| Encounter | [`AI/ColossusAgent`](../Assets/_Project/Scripts/Encounter/AI/ColossusAgent.cs) coordina los dos niveles de decisión. [`EncounterDirector`](../Assets/_Project/Scripts/Encounter/EncounterDirector.cs) solicita Resolución al perder. [`EncounterTuning`](../Assets/_Project/Scripts/Encounter/EncounterTuning.cs) incorpora hunt. |
| Player | [`ClimberSync.View`](../Assets/_Project/Scripts/Player/ClimberSync.View.cs), [`ClimberLife`](../Assets/_Project/Scripts/Player/ClimberLife.cs) y [`ClimberMotor`](../Assets/_Project/Scripts/Player/ClimberMotor.cs) resuelven la posición, la vida y el empuje. [`ClimberCamera`](../Assets/_Project/Scripts/Player/ClimberCamera.cs) y [`ClimberInput`](../Assets/_Project/Scripts/Player/ClimberInput.cs) controlan la respuesta local. [`MovementTuning`](../Assets/_Project/Scripts/Player/MovementTuning.cs) y [`ControlPreferences`](../Assets/_Project/Scripts/Player/ControlPreferences.cs) exponen sus ajustes. |
| Tuning y guía | Se actualizaron [`MovementTuning.asset`](../Assets/_Project/Tuning/MovementTuning.asset) y [`ControlPreferences.asset`](../Assets/_Project/Tuning/ControlPreferences.asset). Los valores de hunt y combat se inicializan en sus clases serializables. [`README.md`](../README.md) incorpora la guía de prueba y autoría. |

### Pruebas nuevas y adaptadas

En Tests/EditMode se añadieron [`GolemContactTests`](../Assets/_Project/Tests/EditMode/GolemContactTests.cs), [`HuntPerceptionTests`](../Assets/_Project/Tests/EditMode/HuntPerceptionTests.cs), [`HuntSegmentTests`](../Assets/_Project/Tests/EditMode/HuntSegmentTests.cs) y [`PlayerImpactTests`](../Assets/_Project/Tests/EditMode/PlayerImpactTests.cs). [`ColossusStatesTests`](../Assets/_Project/Tests/EditMode/ColossusStatesTests.cs) y [`ColossusShakeTests`](../Assets/_Project/Tests/EditMode/ColossusShakeTests.cs) miden el reposo y el descenso del FBX. [`SurfaceMeterTests`](../Assets/_Project/Tests/EditMode/SurfaceMeterTests.cs) compara las superficies reales, incluidas las dos centrales adicionales.

En Tests/PlayMode se amplió [`VictoryTests`](../Assets/_Project/Tests/PlayMode/VictoryTests.cs) con el anfitrión reutilizable y se añadió [`VictoryTests.Impacts`](../Assets/_Project/Tests/PlayMode/VictoryTests.Impacts.cs). [`ANDES.Tests.PlayMode.asmdef`](../Assets/_Project/Tests/PlayMode/ANDES.Tests.PlayMode.asmdef) incorpora la referencia a ANDES.Player solo para las pruebas.
