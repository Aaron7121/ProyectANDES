"""Ejecutar desde Blender con EnemigoParamo abierto. Solo exporta los siete clips."""
from pathlib import Path
from tempfile import TemporaryDirectory

import bpy


def exportar():
    destino = Path(__file__).resolve().parents[2] / "Assets/_Project/Art/Titans/Golem"
    if not (destino / "Golem.fbx").exists():
        raise RuntimeError("Abre desde el repositorio el script en Tools/Blender.")
    escena = bpy.context.scene
    rig = escena.objects["Esqueleto"]
    ad = rig.animation_data
    nombres = ["Caminar", "Ataque1", "Sacudida", "DespertarNuevo",
               "Alerta", "GiroIzquierda", "GiroDerecha"]
    acciones = [bpy.data.actions[n] for n in nombres]
    if any(len(a.slots) != 1 for a in acciones):
        raise RuntimeError("Cada acción necesita una única ranura para Esqueleto.")
    if (bpy.context.view_layer.objects.active != rig or bpy.context.selected_objects != [rig]
            or rig.mode not in ("OBJECT", "POSE") or rig.data.pose_position != "POSE"):
        raise RuntimeError("Selecciona solo Esqueleto en modo objeto o pose, con la pose activa.")
    if escena.render.fps != 30 or escena.render.fps_base != 1:
        raise RuntimeError("Los contactos del gólem están calibrados a 30 fps.")
    accion, slot, modo = ad.action, ad.action_slot, rig.mode
    inicio, fin = escena.frame_start, escena.frame_end
    frame, sub = escena.frame_current, escena.frame_subframe
    pose = {b.name: b.matrix_basis.copy() for b in rig.pose.bones}
    with TemporaryDirectory() as tmp:
        archivos = []
        try:
            bpy.ops.object.mode_set(mode="OBJECT")
            for clip in acciones:
                nombre = "Despertar" if clip.name == "DespertarNuevo" else clip.name
                ruta = Path(tmp) / f"Golem@{nombre}.fbx"
                ad.action = clip
                ad.action_slot = clip.slots[0]
                escena.frame_start, escena.frame_end = map(int, clip.frame_range)
                escena.frame_set(escena.frame_start)
                estado = bpy.ops.export_scene.fbx(
                    filepath=str(ruta), axis_forward="-Z", axis_up="Y", apply_unit_scale=True,
                    apply_scale_options="FBX_SCALE_ALL", use_armature_deform_only=True,
                    add_leaf_bones=False, primary_bone_axis="Y", secondary_bone_axis="X",
                    path_mode="STRIP", use_selection=True, object_types={"ARMATURE"},
                    bake_anim=True, bake_anim_use_all_bones=True, bake_anim_use_nla_strips=False,
                    bake_anim_use_all_actions=False, bake_anim_force_startend_keying=True,
                    bake_anim_step=1.0, bake_anim_simplify_factor=0.0)
                if "FINISHED" not in estado or ruta.stat().st_size < 20480:
                    raise RuntimeError(f"Falló la exportación de {clip.name}")
                archivos.append(ruta)
        finally:
            ad.action = accion
            if slot:
                ad.action_slot = slot
            for b in rig.pose.bones:
                b.matrix_basis = pose[b.name]
            escena.frame_start, escena.frame_end = inicio, fin
            escena.frame_set(frame, subframe=sub)
            bpy.ops.object.mode_set(mode=modo)
        for ruta in archivos:
            (destino / ruta.name).write_bytes(ruta.read_bytes())
    print("Siete clips listos. En Unity, calibra los apoyos desde ANDES > Coloso.")


if __name__ == "__main__":
    exportar()
