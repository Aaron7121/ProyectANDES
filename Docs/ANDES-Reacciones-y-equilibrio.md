# Reacciones del escalador y equilibrio sobre el coloso

## Ajustar la reproducción y el bloqueo

Abre `Assets/_Project/Tuning/AnimationTuning.asset` y busca **Reacciones en el suelo**. Hay cinco desplegables. La duración al lado del título se calcula a partir del clip del controlador, el tramo elegido y su velocidad.

| Campo | Ejemplo | Efecto |
| --- | --- | --- |
| Velocidad (×) | 1,5 | Reproduce el tramo un 50 % más rápido. Con 1 conserva el ritmo original y con 0,5 dura el doble. |
| Inicio (%) | 20 | Omite el primer 20 % del clip importado. |
| Fin (%) | 70 | Termina al llegar al 70 % del clip. Con inicio 20 y fin 70 se reproduce el 50 % de la animación. |
| Bloquear controles | Activado | Bloquea las acciones solo durante ese tramo. La cámara y el reinicio siguen disponibles. |

El bloqueo se calcula junto con la duración. Al subir la velocidad, se acorta. Para inmovilizar al personaje solo mientras cae de frente, activa la casilla en **Caída de frente** y desactívala en **Levantarse de frente**. Para bloquear la secuencia completa, marca las dos casillas. Las reacciones de espalda se ajustan de forma independiente.

En Play Mode inicia una partida con el escalador local y ponte de pie sobre una superficie firme. En el mismo Inspector, **Prueba local** ofrece **Ataque**, **De frente**, **De espaldas** y **Detener**. Estas pruebas reproducen la secuencia y su bloqueo sin generar golpes, daño ni empujes. Los cambios se leen al empezar cada tramo. Vuelve a pulsar el botón para repetir con los nuevos ajustes. Los cambios del ScriptableObject se guardan incluso al salir de Play Mode.

## Ondas de ataque

Cuando el anfitrión confirma un golpe no mortal con `ClimberHit`, `ClimberLife` notifica a cada copia mediante `HitReceived`. Solo el dueño aplica el empuje. El asset del proyecto reproduce del 20 % al 90 % de «Tropieso Attaque» a 1,2×. El porcentaje se aplica al tramo importado, fotogramas 12 a 88 a 30 fps. La capa `Reactions` se funde con la locomoción al final del tramo. El FBX original se conserva entero.

Con el bloqueo activado, durante esos 1,48 s se bloquean movimiento, salto, agarre, carrera, activación y ancla. La cámara y el reinicio siguen disponibles. Otro impacto válido reinicia la reacción. Perder el apoyo o reaparecer la interrumpe. Para ver el clip útil entero usa inicio 0 y fin 100. Los tiempos de mezcla están en `AnimationTuning`.

## Sacudida · revisión de la regla de juego de ADR-020

El aviso dura al menos 1,5 s. El riesgo de perder el equilibrio empieza en la fase activa. Quien se agarra conserva la regla de resistir consumiendo aliento, y desde el 25 de diciembre de 2026 puede trepar en los dos respiros entre latigazos (ADR-036). Para el equilibrio, los tres latigazos son una sola Sacudida. Con las casillas de bloqueo de caída y levantamiento desactivadas, quien está de pie puede contrarrestar el desplazamiento, saltar o agarrarse incluso durante la reacción. Las ondas de los pies siguen afectando a quienes están en tierra.

`GroundBalance` mide la aceleración del mismo punto local en tres poses del apoyo. Combina la aceleración opuesta proyectada en el plano con el cambio de la componente de gravedad cuesta abajo. Así, los pasos propios y una inclinación constante no acumulan impulso. Se limita y suaviza la señal y se descartan las muestras al cambiar de apoyo, saltar, reaparecer o perder continuidad temporal.

| Señal filtrada con los valores iniciales de `ClimbTuning` | Resultado |
| --- | --- |
| Menos de 4,5 m/s² | El cuerpo se inclina en la dirección de la inercia, hasta un máximo de 13° |
| Desde 4,5 m/s² o golpe casi lateral | Resbalón corto a 1,6 m/s iniciales |
| Desde 11 m/s² y proyección sobre el frente de al menos 0,32 en valor absoluto | Deslizamiento a 3,6 m/s iniciales y caída de frente o de espaldas según el signo |

El anfitrión decide con la pose local recibida. Puede confirmar un resbalón y un derribo por jugador y Sacudida. Envía el apoyo, comienzo de la Sacudida, contador de teletransporte, velocidad local y reacción. El dueño aplica el desplazamiento durante 0,48 s con frenado y colisiones, y sigue replicando su pose local. La orientación cambia la pareja de clips. La fuerza define hacia dónde resbala.

Sobre suelo pisable, `FallForward` enlaza con `RiseProne` y `FallBackward` con `RiseSupine`. Al perder apoyo se interrumpe la secuencia y el motor conserva el movimiento restante al entrar en caída libre. La cuerda sigue resolviendo el límite de distancia. Antes de dar el paso del jugador, el motor mueve la cápsula con el apoyo. Si un barrido de la cápsula detecta un obstáculo, deja que el controlador resuelva el choque.

## Dónde ajustar la respuesta

Los assets de ajuste están en `Assets/_Project/Tuning`. Empieza por cambiar una sola variable y repetir la misma orientación.

| Asset o componente | Qué cambiar |
| --- | --- |
| `ClimbTuning` → Equilibrio de pie durante la Sacudida | Sube `Balance Fall Threshold` si se cae demasiado. Baja `Balance Slip Threshold` para que empiece a resbalar antes. Mantén el umbral de caída por encima del de resbalón. |
| `ClimbTuning` → `Balance Forward Dot` | Aumenta el valor para exigir que la fuerza esté más alineada con el frente o la espalda. Con 0,32 la zona lateral abarca unos 19° a cada lado de la perpendicular. |
| `ClimbTuning` → `Balance Step Speed`, `Balance Fall Speed`, `Balance Slide Seconds` | Ajustan el desplazamiento. Con frenado lineal, un impulso aislado en plano recorre velocidad inicial × duración ÷ 2. Los valores iniciales dan unos 0,38 m y 0,86 m antes de sumar movimiento propio o choques. |
| `ClimbTuning` → `Balance Tilt Seconds`, `Balance Response Seconds`, `Balance Lean Degrees` | El primero aumenta el efecto del cambio de inclinación. El segundo suaviza los golpes cortos al subirlo. El tercero cambia solo la pose visual. |
| `AnimationTuning` → Tropiezo por ataque | El asset usa 1,2×, inicio 20 %, fin 90 % y bloqueo activo. Para volver a la primera mitad, usa 1×, inicio 0 % y fin 50 %. |
| `AnimationTuning` → Caídas y levantamientos | Ambas caídas van a 1,5×. La de frente comienza al 20 % y la de espaldas al 19 %. Los levantamientos se reproducen completos a 1×. Las cuatro fases permiten moverse. |
| `AnimationTuning` → `Reaction Blend Seconds` y `Get Up Blend Seconds` | Mezcla de entrada y recuperación. El segundo también suaviza el final del tropiezo corto. |
| `ColossusTuning` → Sacudida | Duración del aviso, fase activa y recuperación. El aviso conserva el mínimo de seguridad de 1,5 s. |

### Banco de un jugador

- En una copia local de `Sandbox_Colossus`, selecciona `Tramo vertical (4)` de la pared de práctica o una losa con `Climbable`. Orienta la cara ancha hacia arriba para poder pisarla y añade `PlatformRockingSpike` si falta. El PR conserva la escena original. Usa `Distance` para la amplitud lateral, `Angle` para el giro y `Cycle Seconds` para el periodo. Con 2 m y 2 s, el pico de aceleración de traslación es de unos 19,7 m/s² antes del filtro. Prueba 4 s para reducirlo a unos 4,9 m/s². La dirección del desplazamiento se configura en `Move Axis` y la rotación en `Local Axis`. El eje local debe inclinar la cara que pisas para que cambie la pendiente.
- En el prefab `MovingPlatform`, puedes asignar `MotionBalanceTest` al campo `Tuning` de `MovingBody` en una instancia de prueba. La losa se mueve 1,3 m a cada lado e inclina 10° cada 1,5 s. `Balance Test Seconds` abre una ventana nueva cada 6 s. El ajuste original `MotionTuning` lo mantiene desactivado con cero.
- En ambos casos ponte de pie sobre una cara pisable marcada con `Climbable`. Mira primero en la dirección del movimiento, luego al lado contrario y por último perpendicular a él. El banco de `PlatformRockingSpike` admite un derribo por ciclo. En el coloso el límite se aplica a toda la Sacudida.

## Cómo probarlo

1. En tierra, deja que te alcance una onda mientras intentas moverte. Verifica el empuje, el bloqueo breve y el retorno directo a locomoción. Salta otra onda para esquivarla.
2. En Caos, sube al centro del descanso del pecho y pide la Sacudida con F7 en el anfitrión. Repite de frente, de espaldas y de lado respecto al vaivén. Repite cerca del borde, con y sin agarre.
3. También puedes probar las reacciones en Play Mode desde el menú contextual de `ClimberAnimator` → Reacciones.
4. Revisa con el poncho y la mochila visibles el contacto con el suelo y la velocidad de recuperación. Un paso lateral específico sería una mejora opcional. Se aprovecha el clip de Sacudida existente.

## Verificación en Unity 6000.3.28f1

En una copia aislada pasaron las 752 pruebas de Edit Mode y las 9 pruebas de Play Mode de `VictoryTests.Solo_`. Se comprobaron los cinco grupos del Inspector, el cálculo de duración, los puntos de inicio y fin, velocidades diferentes por clip y la liberación de los controles al detener la prueba. También se comprobó la onda con teclado simulado, las parejas de caída y recuperación, la interrupción por teletransporte, la Sacudida sobre el pecho, el banco de movimiento brusco, el borde de la losa y el script de Test Wall sobre una losa de prueba.

Queda por validar la versión final con 2 y 4 jugadores. Conviene colocar dos personajes en sentidos opuestos, repetir al aterrizar justo al comienzo del vaivén y comprobar en cada pantalla qué pareja de clips se reproduce. En una prueba anterior con dos jugadores una copia se perdió una reacción al interpolar el cambio de apoyo. Se añadió una espera para esa pose.

### Referencias

En [The Making of Shadow of the Colossus, pp. 14–15](https://www.froyok.fr/blog/2012-10-breakdown-shadow-of-the-colossus-pal-ps2/resources/making_of_sotc.pdf#page=14), el equipo explica el doble péndulo del personaje agarrado, combinado con animación de autor e IK. ANDES ya usa un enfoque parecido en `ClimberVisual` para el agarre. La regla de deslizamiento de pie descrita arriba es una propuesta para ANDES. La fuente no especifica una fórmula de derribo de pie.

En [Physics Animation in Uncharted 4, GDC 2017](https://www.naughtydog.com/blog/naughty_dog_gdc_2017), Naughty Dog describe cómo superpuso simulación física a la animación de juego para comunicar inercia. Para ANDES interesa conservar la separación entre la pose visual y la decisión jugable del anfitrión.
