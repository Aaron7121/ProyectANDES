# Paso del vacío · primera versión

Abre [Sandbox_Inicio](../Assets/_Project/Sandbox/Scenes/Sandbox_Inicio.unity) y pulsa Play. El banco usa el mismo modo de conexión que Sandbox_Colossus. La variante ClimberInicio coloca a los jugadores frente al volcán. El [prefab del recorrido](../Assets/_Project/Sandbox/Prefabs/PasoDelVacio/PasoDelVacio.prefab) tiene seis grupos de piezas editables en ProBuilder.

El objetivo de la prueba es llegar a la terraza superior del segundo muro del valle. La distancia longitudinal se mide desde la aparición, en metros hacia el volcán. El recorrido empieza en Z 946 y termina en Z 723. Las medidas de salto se toman entre bordes.

## Leer el camino

Una raya naranja en la salida identifica A. Dos rayas cian identifican B. Los travesaños claros señalan las caras que se pueden agarrar. Una X bajo el techo sugiere dónde clavar. Las flechas del nivel inferior apuntan al retorno. Las marcas carecen de colisión.

| Tramo | A · izquierda | B · derecha | Dónde volver a juntarse |
| --- | --- | --- | --- |
| 01 · Patio, 0–23 m | Toque de 1,30 m a +0,40 bajo dintel, luego salto de 1,95 m a +1,10 | Primero el salto alto y después el toque bajo dintel | Salto de 2,15 m a +1,00 hasta el primer mirador |
| 02 · Quebrada, 23–82,5 m | Saltos a nivel de 5,60–6 m con desplazamientos laterales | Subidas y bajadas de hasta 1 m. El salto largo baja 1 m y cruza 6,75 m | Isla que atraviesa el arroyo y plataforma anterior a la pared |
| 03 · Doble pared, 82,5–105 m | Tras agarrarse a 6,60 m, trepar 9,30 m, recuperar y saltar 5 m de lado hacia el segundo largo | Mismo acceso. Caminar por la repisa hacia fuera y cruzar de vuelta por la pared sobre una franja lisa de 1,50 m | Cresta a cota 81,50 tras un segundo largo de 9,70 m |
| 04 · Techos, 105–155 m | Techo a 5,35 m, cuerda de 4 m y recepción a 7,70 m de la X | Techo a 7,35 m, cuerda de 6 m y recepción a 8,25 m de la X | Plataforma ancha antes de trepar los 6,30 m al filo |
| 05 · Pozo, 155–204 m | Cadena de cuatro sobre un vacío liso de 18 m | Tres descensos de 6 m con cornisas de 2 m de ancho, alternando lados | Paso lateral de 1,60 m de ancho entre cabeceras y plataforma común al fondo |
| 06 · Salida, 204–223 m | Salto a pared y desplazamiento a la izquierda en la repisa | Salto a pared y desplazamiento a la derecha en la repisa | Camino superior tras dos largos de 9,10 m con descanso intermedio |

## Decisiones de equipo que interesa observar

**Techos.** Los dos huecos completos miden 13,70 y 14,25 m. Cada jugador sube por la cara interior del pilar lateral y avanza bajo la viga. La X queda 6 m más allá del borde. Clavar o reutilizar el ancla, soltar el agarre, dar cuerda con correr y soltar el ancla en la salida del vaivén. Si se atan dos al mismo punto, uno debe seguir agarrado mientras el otro cuelga. El siguiente puede esperar su turno sin atarse. Si llegan muy separados, tendrán que decidir si compensa gastar otra de las diez anclas del encuentro.

**Pozo.** El jugador que sostiene la cadena debe quedarse junto al borde. La propuesta es que los otros tres se descuelguen en paralelo hasta unos 6 m por tramo, dentro de los 15 s de resistencia. Cuando el primero alcance el fondo, los de arriba aún tienen que resolver su propia bajada. Pueden recoger cuerda y pasar a las cornisas. Con dos o tres jugadores se puede ir directamente por allí. En pareja, probar el contrapeso cayendo por caras opuestas de la misma cornisa antes de soltarse sobre la terraza inferior. En trío, ensayar primero el descenso de uno con apoyo y después el contrapeso de los dos restantes. Son hipótesis de juego. Una caída directa de 18 m cuesta unos 65 de vida y permite atajar si se acepta el daño.

## Estado de la prueba

- Unity 6000.3.28f1 confirmó suelo y espacio para las cuatro posiciones de aparición. Con un anfitrión aparecieron los 23 agarres activos y las 10 anclas disponibles.
- Se probaron por separado con el controlador real el primer salto corto y el alto, el salto con carrera de 5,80 m y la captura de la primera pared tras 6,60 m. Los dos techos respondieron a la consulta de agarre.
- La estimación a 60 Hz de los péndulos parte del reposo bajo la X, bombea en la dirección del movimiento y suelta hacia delante. Con 4 y 6 m de cuerda respectivamente hay trayectorias que alcanzan ambas recepciones. Falta medir el cruce completo en Play con su cámara, colisiones y gasto real de aliento.
- Pendiente en Multiplayer Play Mode con 2 y 4 jugadores. Probar ambas rutas simultáneamente, salida escalonada, reutilización y agotamiento de anclas, recuperación tras fallos, resistencia de la cadena y último jugador en bajar. Registrar si el grupo puede evitar una lección caminando por el fondo o los laterales.
- El borrador usa geometría fija, daño y reaparición del encuentro actual. No hay puertas por número de jugadores, puntos de control nuevos ni reposición de anclas en las plataformas.
