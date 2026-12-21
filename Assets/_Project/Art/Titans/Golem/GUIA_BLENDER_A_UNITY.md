# Coloso gólem: de Blender a Unity

Guía para cuando cambies algo del coloso en Blender (descansos, puntos débiles, zonas, forma o animaciones) y quieras
verlo en Unity. Escena: la que tengas abierta en `ModelosAssets\ENEMIGO1` (hoy `EnemigoParamo1_RuinaDescanso.blend`; fuera del
repo: haz copia de seguridad).

## La regla de siempre

Cualquier cambio sigue estos cuatro pasos, en este orden:

1. **Blender: guarda** con Ctrl+S. Ningún script guarda por ti.
2. **Blender: exporta.** Pestaña *Scripting* > *Open* > `scripts_animacion\exportar_a_unity.py` > *Run Script*
   (Alt+P). Da igual la acción o el fotograma que tengas: el script lo deja todo como estaba. Para ver su informe,
   abre *Window > Toggle System Console* antes de ejecutarlo.
3. **Unity: monta.** Espera a que Unity termine de importar y ejecuta **ANDES › Coloso › Montar gólem en el prefab**.
   Lee la línea `[ColossusGolemBuilder] Gólem montado…` en la consola (más abajo, qué debe decir).
4. **Unity: prueba** en Play en `Sandbox_Colossus`.

Si el paso 2 falla, no sigas: el script se detiene antes de dejar archivos rotos y dice por qué.

## Qué exporta el script

En `Assets/_Project/Art/Titans/Golem`:

| Archivo | Qué lleva |
|---|---|
| `Golem.fbx` | La malla «Coloso» con sus pesos, el esqueleto, los descansos `Descanso_*` y un marcador por cada `PD_*`. También las zonas y la flora en el color de los vértices, para los shaders. |
| `GolemAgarre.fbx` | La capa de agarre «AgarreColoso» con sus zonas (AG_Escalable, AG_Ancla, AG_Peso, AG_Liso): es por donde se escala. |
| `Golem@Caminar.fbx`, `@Sacudida`, `@Ataque1`, `@Despertar` | El exportador general incluye estas cuatro acciones. Para incluir los giros, la alerta y el despertar actualizado, completa el paso de animaciones indicado abajo. |
| `Golem_BaseColor.jpg`, `Golem_Normal.jpg`, `Golem_MetallicSmoothness.png` | Las texturas. |

## Según lo que cambies

### Poner o mover un descanso (plataforma)

1. Crea una malla y llámala `Descanso_<lo que sea>` (por ejemplo `Descanso_Lomo_2`).
2. Su cara de arriba debe medir **2 × 2 m de juego como mínimo** (0,67 × 0,67 en Blender, porque el coloso va a
   tamaño 3).
3. Ponla con el coloso de pie y emparéntala al hueso que la lleva: selecciona la plataforma, luego el esqueleto, entra
   en *Pose Mode*, elige el hueso y pulsa **Ctrl+P > Bone**. Sin esto, no se mueve con el coloso y Unity no la monta.
4. Ejecuta `scripts_agarre\2_calcular_rutas.py` para ver cómo cambian las rutas.
5. La regla de siempre.

En Unity sale con MeshCollider y se pisa y se mueve con su hueso. Su forma (bisel incluido: los modificadores se
aplican al exportar) llega tal cual.

**El material no viaja.** El FBX solo lleva texturas de imagen, y `AG_Piedra_Descanso` es procedural (Voronoi, ruido,
rampa y relieve), así que en Unity no existe. En su lugar, todos los descansos usan `Descanso.mat` con el shader
`ANDES/DescansoPiedra`, que copia esos mismos nodos con sus números. Si cambias el material en Blender, cambia a mano
los números equivalentes en `Descanso.mat` (el montador no los toca), o avísame. Si quieres una textura pintada o
distinta por plataforma, hay que hornearla a imagen en Blender: dímelo y preparo el paso.

### Mover un punto débil

1. Mueve su empty `PD_<Nombre>` (Pata, Lomo, Cabeza). Tiene que quedar **sobre la superficie escalable del hueso que
   lo lleva** y **emparentado a ese hueso** (Ctrl+P > Bone, como los descansos). Si el hueso no es el dueño de la
   piedra de debajo, el punto no se puede activar.
2. Ejecuta `scripts_agarre\4_reparar_arte.py`: aplana la zona del punto en el arte y en el agarre para que el signo
   quede bien puesto. También vuelve a soldar y a tapar huecos, cosa que no hace daño.
3. Ejecuta `2_calcular_rutas.py`.
4. La regla de siempre. El exportador limpia la flora alrededor de cada punto y el montador pone el signo mirando hacia
   afuera de la piedra.

### Añadir un punto débil nuevo

Como en el apartado anterior, con un `PD_<NombreNuevo>`. Además, en Unity, en
`Assets/_Project/Tuning/EncounterTuning.asset` > *Puntos débiles de este coloso*, añade una entrada con **el mismo
nombre**. El montador le pone el hueso, el centro y la normal; tú no tienes que escribirlos. El orden de la lista es
el orden en red: no lo cambies a mitad de una prueba entre dos PCs.

### Cambiar qué se escala y qué no (pintar zonas)

1. En «AgarreColoso», en *Edit Mode*, asigna a las caras el material que toca: **AG_Liso** no se escala, **AG_Peso**
   cede con 2 o más escaladores y **AG_Escalable** o **AG_Ancla** se escalan.
2. Ejecuta `2_calcular_rutas.py`.
3. La regla de siempre. La flora sigue sola a lo escalable, porque el exportador la saca de esas zonas.

### Cambiar la forma del coloso (malla «Coloso»)

- Si son retoques pequeños: ejecuta `3_ajustar_y_aplanar.py`, que vuelve a encajar el agarre con el arte, luego
  `5_cubrir_arte.py`, que saca el agarre hasta la piedra en lo liso y donde el arte llega más lejos (sin él te hundes
  en la piedra al pisar lo liso), y después `2_calcular_rutas.py`.
- Si cambia mucho la forma: avísame antes. `1_generar_agarre.py` rehace la capa de agarre, y lo pintado habría que
  pasarlo a la nueva.
- Después, la regla de siempre.

### Si te hundes en la piedra o caes dentro del coloso

Lo que se pisa en Unity es «AgarreColoso», no la piedra que ves. Donde la piedra sobresale del agarre, te ves metido en
ella; donde llega más lejos que el agarre, no hay nada debajo y caes. Ejecuta `5_cubrir_arte.py` (deja su informe en el
texto «Informe_cubrir»), luego `2_calcular_rutas.py` y la regla de siempre. Si sigue pasando en un sitio concreto, dime
dónde: puede ser una púa del arte que el agarre no sigue, o una costura entre huesos (mira la línea `costuras:` del
montaje).

### Cambiar una animación

1. Guarda el archivo de Blender con las siete acciones a 30 fps. Conserva los nombres `Caminar`, `Sacudida`, `Ataque1`, `DespertarNuevo`, `Alerta`, `GiroIzquierda` y `GiroDerecha`.
2. Selecciona solo `Esqueleto` en modo pose u objeto. Desde Scripting abre [exportar_clips_golem.py](../../../../../Tools/Blender/exportar_clips_golem.py) y ejecuta Alt+P. El script hornea las restricciones cada fotograma y exporta solo los siete FBX. `DespertarNuevo` ocupa el archivo `Golem@Despertar.fbx` para conservar la referencia del prefab.
3. Para cambios exclusivos de animación basta con esperar la importación y ejecutar **ANDES › Coloso › Calibrar los siete clips del gólem**. Si cambias también la geometría, ejecuta el exportador general primero, después el de siete clips y monta el prefab antes de calibrar.
4. Comprueba los apoyos con `GolemContactTests`. Si cambia el momento de aterrizaje, actualiza las fases en `GolemClipSetup` antes de calibrar. El comando calcula posiciones de apoyo, enlaza los clips y actualiza el radio de giro. Los giros actuales son ciclos de 14° sin rotación de raíz. Unity controla el rumbo.

El 17 de diciembre de 2026 Joel autorizó una excepción a ADR-004 para crear únicamente las acciones `Alerta`, `GiroIzquierda` y `GiroDerecha` con asistencia de IA en Blender.

## Qué debe decir el montaje en la consola de Unity

- `capa de agarre: N caras escalables, M lisas`. Si dice «Falta GolemAgarre.fbx», no se exportó la capa de agarre.
- `costuras: …` y `faldones entre piezas: N caras de solape`. El choque va en una pieza rígida por hueso; al animar,
  la unión entre dos huesos se abre, y cada pieza se alarga sobre su vecina lo que se abre esa unión en los cuatro
  clips. Si dice que una costura «se abre X m más que su faldón», en esa unión puede quedar un hueco en los momentos
  más bruscos (hoy pasa en el hombro delantero derecho, en la Sacudida).
- `plataformas: N`: cuenta los descansos que pusiste.
- `Pata: HindRightLower (de Blender…)`, y lo mismo para cada punto. Si sale `(sin empty PD_…)`, ese punto no se leyó
  de Blender: revisa su nombre y que esté emparentado a un hueso.
- `flora de páramo en lo escalable` y `signo en los puntos débiles`.

## No hagas

- No cambies el nombre de los huesos, ni de «Esqueleto», «Coloso» o «AgarreColoso».
- No excluyas de la capa de vista (la casilla de la colección) una colección donde haya algo que se exporta: ocultar
  sí vale, excluir no.
- No muevas ni cambies el nombre de los archivos exportados en Unity.

## Ajustes que no necesitan Blender

Todo esto está en Unity y se cambia sin volver a exportar:

| Qué | Dónde |
|---|---|
| Musgo bajo | `GolemFlora.mat` |
| Pasto | `GolemPasto.mat` (el reparto se ve al darle a Play) |
| Piedra | `Golem.mat` |
| Piedra de los descansos | `Descanso.mat` |
| Signo (tamaño, brillo, pulso) y radio para revelarlo | `EncounterTuning.asset` |
| Tamaño del coloso | `ColossusTuning.asset`; después, vuelve a montar |

## Al subirlo a git

Sube los `.fbx`, las texturas, `Golem/Partes/*.asset`, los materiales, el prefab y los ajustes que cambiaron. Los
binarios van por Git LFS (ya lo hace `.gitattributes`). El `.blend` no está en el repo.
