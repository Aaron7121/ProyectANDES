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

## Banco de red

Escena `Assets/_Project/Sandbox/Scenes/Sandbox_Bench.unity` para probar todo lo de red sin Relay: conexión directa a
`127.0.0.1:7777` y latencia controlada. Se usa desde el S1 y es la escena de medición del hito del S2.

1. Si la escena no existe, créala con **ANDES › Banco de red › Crear escena** (también crea el preset de latencia y la
   añade a la lista de build). No sobrescribe nada.
2. **Window › Play Mode › Scenarios**: escenario `Banco 2J` con el Editor y un Additional Editor Instance; para
   4 jugadores, `Banco 4J` con tres. Los escenarios no se versionan: cada persona los crea una vez.
3. Play con la escena abierta: `NetBenchBootstrap` hace anfitrión al Editor principal y cliente a cada instancia
   adicional. Para invertir roles, etiqueta los jugadores `Host` o `Client`
   (**Edit › Project Settings › Multiplayer › PlayMode › Player Tags**); la etiqueta manda sobre la regla anterior.
4. Latencia: el componente `NetworkSimulator` (paquete Multiplayer Tools) del objeto `NetworkManager` usa el preset
   `Assets/_Project/Sandbox/Settings/Latencia100ms.asset`: 50 ms de retardo por paquete, 0 de jitter, 0 % de pérdida.
   Solo actúa en los clientes (`NetBenchBootstrap` lo apaga en el anfitrión) y retrasa lo que el cliente envía y lo que
   recibe, así que añade 100 ms de RTT. Para probar sin latencia, desactiva el componente; se ajusta en vivo desde el
   Inspector.
5. Medir: cada cliente muestra el RTT arriba a la izquierda y lo escribe en la consola cada 5 s. **Ojo:** UTP marca el
   envío y la llegada de cada paquete una vez por frame, así que la lectura nunca baja de un frame de ese cliente.
   El 8 nov 2026, con 2 jugadores, el cliente leía unos 106 ms con el simulador y 110–115 ms sin él: todo indica que la
   lectura estaba limitada por los frames de la instancia adicional (unos 9 fps), así que no valida el perfil. Hay que
   repetirla con el cliente por encima de 30 fps.

**Dos PCs (playtest, E1 #37).** El mismo banco se conecta entre máquinas con un menú en pantalla, sin latencia
simulada:

1. En tu PC, con la escena del banco guardada (con la pared dentro): **ANDES › Banco de red › Compilar build para 2 PCs
   (Windows)**. Sale en `Builds/Banco/` (ignorada por Git). Copia la carpeta entera al otro PC.
   Para el hito del S2 (#57), **Compilar build de plataforma móvil para 2 PCs (Windows)**: compila `Sandbox_Moving`
   en `Builds/BancoMovil/`. La sonda de S2-2 mide sola en cada PC y deja los informes en `BenchRuns/`, junto al `.exe`.
   La build se hace con los `.asset` de `Tuning/` tal como están en disco.
2. Abre `ANDES-Banco.exe` en los dos. Uno crea la partida y el otro se une:
   - **Red local** (misma red o cable): el anfitrión pulsa *Crear partida* y le dice al otro una de «Mis direcciones»;
     el otro la escribe y pulsa *Unirse*. Windows pedirá permiso de cortafuegos al anfitrión la primera vez: acéptalo
     para redes privadas (puerto UDP 7777).
   - **Internet (Relay)**: el anfitrión pulsa *Crear partida y obtener código* (queda copiado al portapapeles y se ve
     arriba a la izquierda); el otro lo escribe y pulsa *Unirse*. Usa los servicios de Unity con cuenta anónima, como
     en el S0.
3. Para hacer de anfitrión o de cliente desde el Editor en vez de la build, marca **ANDES › Banco de red › Conexión
   manual (2 PCs)** y da a Play: sale el mismo menú. Desmárcalo para volver al arranque automático de Multiplayer Play
   Mode. Es una preferencia de tu Editor, no cambia la escena. La etiqueta de jugador `Manual` hace lo mismo para una
   sola instancia.

Los dos extremos tienen que salir del mismo estado del proyecto (la misma build, o el Editor que la compiló): los
objetos de red de la escena deben coincidir. El cliente muestra el RTT real al anfitrión.

El jugador del banco es el escalador (`Assets/_Project/Prefabs/Player/Climber.prefab`): WASD o stick izquierdo para
caminar, ratón o stick derecho para la cámara, Espacio o A para saltar, Shift izquierdo o LB para correr. Al dar a Play
el cursor queda bloqueado en la ventana del juego; `Esc` lo suelta.

Correr (B10, #45; GDD 4.1): de pie y moviéndote sobre suelo pisable, mantén Shift izquierdo o LB (provisional). Vas a
`sprintSpeed` de `MovementTuning` en vez de `walkSpeed`, gastas `sprintCostPerSecond` de `ClimbTuning` y no recuperas
aliento mientras corres. Agotado no corres hasta que la barra se llene. Si saltas corriendo conservas la velocidad en
el aire. Modo alternar: `Sprint Mode = Toggle` en `ControlPreferences.asset`; un toque empieza y otro para, y se apaga
solo al pararte, agarrarte o agotarte.

Agarre: mantén clic izquierdo o gatillo derecho mirando a una superficie con el componente `Climbable` y trepa con
WASD; Espacio se suelta. Desde B8 (#49, ADR-010) vale cualquier ángulo: pared, voladizo, techo o suelo; de pie sobre un
suelo escalable, el agarre se sujeta a él y el escalador queda tumbado. Se mueve en todas direcciones y dobla esquinas
interiores y exteriores, así que puede rodear un bloque o pasar por encima de una pared a su techo sin soltarse. Al
soltar el agarre sobre algo pisable (por ahora, hasta `walkableSlopeLimit` de `MovementTuning`) se pone de pie; si no
hay nada debajo, cae. Solo se pone de pie sin soltar al coronar algo pisable que no es escalable o al bajar trepando
hasta un suelo que no lo es. Al doblar un borde con el stick inclinado, la dirección se mantiene hasta que lo sueltas:
si bajas del techo por el otro lado empujando hacia arriba, sigues bajando.

Agarre en modo alternar (accesibilidad motora, GDD 4.1 y 8): en `Assets/_Project/Tuning/ControlPreferences.asset`,
**Grip Mode = Toggle** (se puede cambiar en juego). Un toque agarra y otro suelta; se apaga solo al terminar la escalada
(soltarse con Espacio o con otro toque, agotarse, o coronar o bajar a algo no escalable), así que cada escalada empieza
con un toque. Si lo activas lejos de una pared, sigue buscando hasta agarrarse o hasta otro toque.

Salto en la pared (B9, #44; GDD 4.1; ADR-014): agarrado, Espacio **sin dirección** te suelta con un impulso hacia
atrás, gratis, como siempre. Espacio **con dirección** (WASD o stick) salta por la superficie hacia ahí, también en
diagonal:

- Un toque: salto corto, 2 m por el 20 % del aliento máximo.
- Mantener: carga un salto más largo y más caro, en proporción a la carga, que sale al soltar. Al máximo (1 s), 4 m por
  el 40 %. Mientras cargas sigues trepando: el stick mueve y a la vez apunta el salto, que sale hacia la última
  dirección. Trepar gasta aliento como siempre, así que moverte mientras cargas reduce lo que podrás pagar. La parte de
  arriba de la barra de aliento se estrecha y muestra lo que costará el salto si lo sueltas ya.
- El aliento se paga de golpe al saltar. Si no alcanza para lo que cargaste, sale el salto que puedes pagar; si no
  alcanza ni para el corto, no saltas. Pagar con todo lo que queda te deja agotado y no te agarras al llegar.
- El salto va recto a la distancia a la que colgabas, así que cruza un hueco sin agarre (el de 1,5 m de la pared de
  práctica). Lo corta lo que encuentre por el camino. Al terminar, si mantienes el agarre y hay superficie escalable
  delante, te agarras; si no, caes desde ahí. No termina la escalada: en modo alternar el agarre sigue encendido.
- **Hacia abajo, en una pared o un voladizo, sale hacia atrás** (decidido el 12 nov 2026): con el stick a menos de
  30° de abajo (`backJumpAimAngle`) el salto te separa de la pared, en horizontal y algo hacia arriba, y caes con ese
  impulso: unos 2 m con un toque y 4 m cargado, a la altura de salida. Se carga y cuesta igual que el salto en la pared.
  Las diagonales hacia abajo siguen saltando por la pared; en un suelo o un techo escalable, abajo también.
- Modo alternar de la carga: `Jump Charge Mode = Toggle` en `ControlPreferences.asset`. Un toque empieza la carga y
  otro la suelta; dos toques seguidos dan el salto corto.

Los números están en `ClimbTuning.asset`, sección «Salto en la pared». En red, el salto es el estado `WallJump`: va en
el espacio local de la superficie de la que salió y se replica igual que la escalada.

Aliento: trepar lo gasta, colgar quieto gasta menos y estar de pie sobre suelo pisable (quieto o caminando) lo
recupera; en el aire ni se gasta ni se recupera. A cero el escalador se suelta y queda agotado: no puede volver a
agarrarse (ni nada que gaste aliento) hasta que la barra se llene (`exhaustionRecoveryFraction`). Los números están en
`Assets/_Project/Tuning/ClimbTuning.asset`. La barra junto al personaje aparece al gastar aliento: su altura es la
cantidad y, agotado, el relleno se estrecha. Es opcional: se apaga con **Visible** del componente `BreathIndicator`
del prefab `Climber`. También ves la barra de cada compañero junto a él.

Vida (B7, #46; GDD 4.7; ADR-011): barra aparte del aliento, horizontal y con muescas, sobre la cabeza; aparece cuando
falta vida. Las caídas la restan según la altura, del punto más alto del vuelo a donde aterrizas: nada hasta 5 m y
100 (toda) a 25 m. Agarrarte en el aire corta la caída. No se cura sola. Con la vida en cero, provisionalmente,
reapareces con la vida llena en tu punto de aparición. Los números están en `Assets/_Project/Tuning/LifeTuning.asset`.
Para probar sin caerte: en Play, en el Editor anfitrión, menú contextual (⋮) del componente `ClimberLife` de cualquier
escalador → **Curar** o **Herir 25**. Activa **Log Damage** para ver cada caída en la consola.

Red: el escalador no lleva `NetworkTransform`. `ClimberSync` envía su pose relativa a la superficie agarrada (o en
mundo si no escala) y los demás la interpolan en el espacio de esa superficie (ADR-006), así que seguirá pegado a ella
cuando se mueva.

Pared de práctica (D1, #33): `Assets/_Project/Prefabs/Level/PracticeWall.prefab`, greybox de ProBuilder de 15 m de
alto y 15,5 m de ancho. Es banco de pruebas del S1 y línea base estática de la H1, no la fase de calma. Mirando la cara
escalable, de izquierda a derecha: tramo vertical de 15 m sin descanso, hueco de 1,5 m sin superficie (se cruzará con
el salto en la pared del S2), tres escalones con repisas a 5 y 10 m, y voladizo de 20° entre 4 y 10 m. El pivote está en
la base de la cara, al centro: colócala con la cara a unos 4 m delante del punto de aparición. Se retoca con las
herramientas de ProBuilder; si se borra, **ANDES › Banco de red › Crear pared de práctica** la regenera.
`ClimbTestWall.prefab` (B4) queda solo porque la escena del banco aún lo usa: cámbialo por la pared de práctica y bórralo.

Arrastra la pared a la escena y **guárdala antes de dar a Play**: las instancias de Multiplayer Play Mode abren la escena
desde disco, y un NetworkObject de escena que solo existe en el anfitrión no aparece en los clientes
(`In-Scene placed NetworkObject soft synchronization failure`).

Spike de pared móvil (C3, #36, desechable): `Assets/_Project/Sandbox/Prefabs/MovingWallSpike.prefab` pone la pared de
práctica sobre una losa que va y viene de lado (4 m, 40 s por vuelta, 0,63 m/s como máximo). La posición sale del tiempo
del servidor en cada máquina, sin NetworkTransform, como hará el coloso. Arriba a la izquierda muestra, en cada
instancia, la velocidad de cada escalador en el espacio de la plataforma y cuenta tirones (más de 3 m/s agarrado) y
saltos de la plataforma; cada 5 s lo escribe en la consola (`[Spike C3]`). Los ajustes están en sus componentes
`MovingPlatformSpike` (eje, amplitud, periodo, mover, `Sync Physics`) y `PlatformJitterProbe`. No lo pongas a la vez
que la pared de práctica quieta en el mismo sitio.

Superficie móvil (S2-1, #54): `Assets/_Project/Prefabs/Level/MovingPlatform.prefab` es la plataforma de producción
que sustituye al spike C3 y anticipa el coloso. Lleva la pared de práctica sobre una losa escalable y se traslada, gira
e inclina a la vez. Si no existe, **ANDES › Banco de red › Crear superficie móvil** la genera junto con su ajuste y con la
escena `Sandbox_Moving.unity` (copia del banco con suelo de 200 m y la plataforma a 25 m del origen); no toca la escena
abierta.

- La pose sale de la hora del servidor en cada máquina (`MovingBody`, módulo Colossus; ADR-002): el anfitrión solo
  publica los parámetros y la hora del cambio, sin NetworkTransform.
- Los números están en `Assets/_Project/Tuning/MotionTuning.asset`: traslación 6 m en 26 s (1,45 m/s de pico), guiñada
  90° en 12 s (47 °/s de pico), cabeceo 20° en 10 s y alabeo 10° en 8 s, con topes de 1,5 m/s, 50 °/s y 30° de
  inclinación. El giro va a unas 3 veces la velocidad de coloso del criterio del hito (15 °/s) para que las pruebas
  sean más duras (pedido por Joel el 12 nov 2026); para medir justo en el criterio, baja `maxAngularSpeed` a 15.
  Si un valor pasa de los topes, el periodo se alarga solo.
- **Se puede editar durante el Play en el anfitrión**: el cambio se mezcla desde el movimiento actual, sin saltar, y
  dura lo necesario para no pasar del doble de los topes. Desmarcar `Moving` lleva la plataforma a su pose de origen:
  es la corrida de control.
- Si en alguna máquina la plataforma salta en un frame (más del doble de su velocidad máxima), la consola avisa con
  `[Superficie]`; en el cliente indicaría que la hora del servidor dio un salto.

En Multiplayer Play Mode el teclado solo llega a la ventana con foco: `Ctrl+F9` a `Ctrl+F12` cambia entre jugadores.

**Mandos:** cada mando mueve a un solo jugador. Al empezar nadie tiene mando; pulsa cualquier botón del mando con la
ventana de un jugador enfocada y ese jugador se lo queda, aunque luego cambies de ventana (la consola dice
`Mando «…» asignado a este jugador`). Los demás jugadores del mismo PC lo ignoran y siguen con teclado y ratón. Con
dos mandos, repite en otra ventana. El mando se suelta al desconectarlo o al parar Play. En dos PCs cada uno usa el suyo
sin hacer nada.

**Memoria:** cada instancia adicional reserva unos 3,6 GB de memoria comprometida, así que `Banco 4J` necesita unos
11 GB libres antes de dar a Play. Sin archivo de paginación en Windows, las instancias fallan con `System out of memory!`
aunque quede RAM física libre.

### Medición del riesgo n.º 1 (S2-2, #55)

En cualquier escena con superficie móvil (hoy `Sandbox_Moving`), cada instancia mide sola lo que ve mientras juegas a
mano. Funciona en el Editor, en cada instancia de Multiplayer Play Mode y en una build con otro PC. No hay bots ni
corridas automáticas: 4 jugadores en un solo PC agotan la memoria (decidido por Joel el 12 nov 2026).

1. Play con al menos 2 jugadores conectados. Arriba a la izquierda sale el recuadro **Banco de medición (S2-2)**:
   «Empieza a medir en 5 s» y luego «Midiendo». Desde ahí muestra, por compañero, los tirones de red por minuto, su
   causa y los agarres perdidos. **F8** lo oculta y lo vuelve a mostrar (en la ventana con foco).
2. Juega: cuélgate, trepa, salta y camina sobre la plataforma mientras se mueve. Para la corrida de control, desmarca
   `Moving` en `Assets/_Project/Tuning/MotionTuning.asset` **antes** de dar Play.
3. Para la latencia de 150 ms, cambia el retardo del `NetworkSimulator` del `NetworkManager` a 75 ms antes de dar Play.
   El de 100 ms es el preset del banco.
4. Al parar Play (o al desconectarse), cada instancia escribe en `BenchRuns/<fecha>-<host|clientN>/`, en la raíz del
   proyecto (no se versiona): `report.md` con el veredicto de lo que vio esa instancia, `summary-*.json` y un CSV con una
   fila por escalador y frame. Cada 15 s guarda lo medido hasta entonces. Adjunta los `report.md` al issue.

Qué mide la sonda (`BenchProbe`), con el criterio aceptado el 12 nov 2026 (`BenchCriteria`):

- **Tirón:** frame en que una copia, en el espacio de su base, se mueve más del doble de lo que el dueño puede moverse
  en ese estado (trepar 1,5 m/s, salto en la pared 6 m/s, de pie 7,3 m/s, caer 31,6 m/s, según los ajustes). No cuentan
  los frames de cambio de base ni de teletransporte.
- **Causa:** *red* si el dueño se movió suave; *dueño* si el salto ya venía en sus datos (agarrarse, doblar una
  esquina: lo arregla la capa visual, no la red); *otra* si esta máquina se atascó ese frame (más de 0,1 s y 3 veces lo
  normal); *propio* para el escalador local.
- **Agarre perdido por red:** el dueño pasa de agarrado a Caer sin soltar, agotarse ni saltar, con la superficie
  recién saltada; o un compañero agarrado cuya superficie no se encuentra en esta máquina durante más de 0,2 s.
- **Pasa** con ≤ 1 tirón de red por minuto en cada compañero y 0 agarres perdidos por red. Si la instancia no vio a
  ningún compañero, sale *incompleta*. El hito se da por pasado cuando pasan los informes de todas las instancias.

## Convenciones

**Ramas:** `main` siempre jugable. Ramas cortas por tarea: `tipo/descripcion-corta`, por ejemplo `feat/agarre-aliento`, `fix/desync-sacudida`.

**Commits:** [Conventional Commits](https://www.conventionalcommits.org/es/v1.0.0/), con el módulo como ámbito y el issue al final.

```
feat(climb): anclaje en espacio local (#12)
fix(net): corrige spawn duplicado del host (#15)
chore(repo): configura LFS
docs(readme): añade convenciones
```

Tipos: `feat`, `fix`, `refactor`, `test`, `docs`, `chore`, `perf`.

**Pull requests:** todo entra a `main` por PR con **autorrevisión diferida** (decidido el 7 nov 2026, TDD sección 9): el desarrollador revisa su PR en una sesión de trabajo distinta a la que lo escribió, marca toda la plantilla y fusiona con *Squash and merge*, borrando la rama. Claude puede dejar una revisión como segunda opinión; no sustituye la lectura propia. El PR dice `Closes #N` para mover la tarjeta del tablero.
Las tareas de red se prueban en Multiplayer Play Mode antes de pedir revisión.

**Escenas y binarios:** una persona por escena a la vez; el trabajo compartido va en prefabs pequeños.
Los `.blend` y `.psd` se bloquean antes de editarlos:

```bash
git lfs lock Assets/Art/coloso.blend
git lfs unlock Assets/Art/coloso.blend
```

**Datos de ajuste:** los números del GDD (aliento, tiempos, distancias) viven en ScriptableObjects, nunca en el código.

**Versiones:** etiqueta al cerrar cada sprint (`v0.0.1` en S0, `v0.1.0` en S1, `v0.2.0` en S2…).

## Definición de terminado

Una tarea se cierra solo si:

- [ ] Funciona en red con al menos 2 clientes en Multiplayer Play Mode.
- [ ] Sus números de ajuste están en un ScriptableObject.
- [ ] Entró a `main` por PR con autorrevisión diferida y *Squash and merge*.
- [ ] Si cambia el diseño, el GDD está actualizado; si cambia la arquitectura, hay un ADR en el TDD.
- [ ] Cumple las decisiones de accesibilidad que le tocan (GDD, sección 8).
