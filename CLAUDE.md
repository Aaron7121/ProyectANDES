# ANDES: guía para Claude Code

Coop online de 2 a 4 jugadores (escalar colosos vivos que se mueven). Prototipo greybox para el 26 feb 2027.
Fuentes de verdad: GDD (qué y por qué) y TDD (cómo, ADR, riesgos), enlazados en el README. Si una tarea
contradice el GDD o el TDD, detente y avisa en lugar de improvisar.

## Motor y versiones (no cambiar sin un ADR nuevo)

- Unity **6000.3.28f1** (6.3 LTS), **URP**. No actualizar editor ni paquetes a mitad de semestre.
- Red: Netcode for GameObjects 2.x, **host-cliente** (listen server) con Relay. **Nunca** autoridad distribuida.
- Entrada: Input System. Cámara: Cinemachine. IK: Animation Rigging. Greybox: ProBuilder.

## Arquitectura de red (ADR-002)

- El **anfitrión** es dueño del coloso, los puntos débiles, la victoria, la Sacudida, el Giro, las caídas y las anclas.
- Cada **cliente** es dueño de su movimiento y su aliento.
- El movimiento del escalador se replica en **espacio local** de la parte del coloso agarrada
  (id de hueso o superficie + posición y rotación locales). Nunca se replican huesos ni física compartida.
- El coloso se replica como estado + momento de inicio + semilla; cada cliente reproduce la animación localmente,
  así que la animación debe ser determinista a partir de estado y tiempo.
- La cuerda es simulación visual local (verlet); solo se replican sus extremos y el evento de tensión.

## Reglas de código

- Un Assembly Definition por módulo en `Assets/_Project/Scripts/<Módulo>/`. No añadas referencias entre
  módulos que no estén en la tabla de dependencias del README; si hace falta una, propón el cambio.
- Todo número de ajuste (aliento, costos, tiempos, distancias, ventana de sincronía) va en un **ScriptableObject**.
  Los valores del GDD son iniciales, no finales.
- Máquinas de estado explícitas para el coloso (Calma, Despertar, Caos, Resolución) y para el encuentro.
- La lógica de simultaneidad de puntos débiles lleva pruebas automáticas (PlayMode tests).
- Toda amenaza del coloso se telegrafía al menos 1,5 s antes (GDD, sección 5.1).
- Accesibilidad: ninguna información esencial solo por sonido o solo por color; el agarre admite modo
  alternar; ninguna acción exige pulsación repetida.

## Flujo de trabajo

- Ramas `tipo/descripcion-corta`; commits en Conventional Commits con el módulo como ámbito: `feat(climb): …`.
- Todo cambio entra por PR con la plantilla de `.github/`. Revisión: autorrevisión diferida del desarrollador
  (otra sesión de trabajo, plantilla completa) y *Squash and merge*. Nunca fusiones tú un PR a `main`.
- El código de red no se da por terminado sin probarlo en Multiplayer Play Mode con 2 y 4 jugadores.
- No edites escenas `.unity` que otra persona pueda tener abiertas; prefiere prefabs.
- Modelos 3D generados con IA: solo a partir de bocetos originales de Joel; cada uno va a la lista de assets del
  TDD 7.1 (herramienta, plan, fecha y licencia) y sus motivos culturales los valida Joel (ADR-019). No generes tú
  motivos culturales ecuatorianos ni animación con IA (ADR-004).
- Binarios (`.png`, `.fbx`, `.blend`, `.wav`…) van por Git LFS; nunca subas un binario sin LFS.

## Fuera de alcance este semestre (MoSCoW: Won't)

Carga y ofrenda, biomas con arte final, segundo coloso, clima y altitud, voz de proximidad propia,
cosméticos y matchmaking público. No los implementes aunque parezcan fáciles.
