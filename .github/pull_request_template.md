## Qué cambia

<!-- Una o dos frases. -->

Closes #

## Cómo probarlo

<!-- Escena, pasos y qué debería verse. Para red: cuántos jugadores en Multiplayer Play Mode. Para assets: prefab y escena donde se ve. -->

## Definición de terminado

- [ ] Funciona en red con al menos 2 clientes en Multiplayer Play Mode (o no toca red).
- [ ] Los números de ajuste están en un ScriptableObject, no en el código.
- [ ] No usa módulos fuera de las dependencias de su `.asmdef` (TDD, tabla 4.3).
- [ ] Si cambia el diseño, el GDD está actualizado; si cambia la arquitectura, hay un ADR.
- [ ] Cumple las decisiones de accesibilidad que le tocan (GDD, sección 8).
- [ ] Puedo explicar cada línea de este PR, incluido el código generado con IA.

## Assets (solo si el PR trae modelos, texturas, audio o escenarios)

- [ ] Los binarios (`.fbx`, `.blend`, `.png`, `.wav`…) van por Git LFS (`git lfs ls-files` los muestra).
- [ ] Está en un prefab o en una escena propia de `Sandbox`, no en escenas que otra persona tenga abiertas.
- [ ] Si viene de una IA o de Mixamo, anoto aquí la herramienta y la licencia (una línea; Joel lo pasa al TDD 7.1).

## Revisión

<!-- PR de Joel: autorrevisión en una sesión distinta a la que se escribió el código (TDD, sección 9).
     PR de un colaborador: lo revisa Joel. No se pide video ni captura. -->

- [ ] Revisé el diff completo en una sesión distinta a la que lo escribí (PR de Joel) o pedí revisión a Joel (PR de colaborador).
- [ ] Para código de red: adjunto el `report.md` o los CSV de la sonda de Multiplayer Play Mode con 2 jugadores (4 si toca el coloso).
- [ ] Se fusiona con *Squash and merge* y se borra la rama.
