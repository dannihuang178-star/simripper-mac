"""Sim Studio: imports sims exported by SimRipper for macOS, sets up their materials and a photo studio."""
import os

import bpy
from bpy.props import EnumProperty, FloatProperty, FloatVectorProperty, PointerProperty, StringProperty
from bpy_extras.io_utils import ImportHelper

from . import extract, materials, studio


def refresh_materials(self, context):
    materials.apply_sliders(self)


def refresh_lights(self, context):
    studio.apply_power(self.light_power)


def refresh_backdrop(self, context):
    studio.apply_backdrop(self.backdrop)


class SimStudioSettings(bpy.types.PropertyGroup):
    skin_glow: FloatProperty(name="皮肤通透", description="光线透进皮肤的程度", min=0, max=1, default=.5, update=refresh_materials)
    skin_gloss: FloatProperty(name="皮肤水光", description="皮肤表面的光泽", min=0, max=1, default=.4, update=refresh_materials)
    eye_gloss: FloatProperty(name="眼神光", description="眼球表面的反光", min=0, max=1, default=.45, update=refresh_materials)
    hair_gloss: FloatProperty(name="头发光泽", min=0, max=1, default=.5, update=refresh_materials)
    hair_soft: FloatProperty(name="发丝柔软", description="0 为清晰裁切，1 为完全柔和的发梢", min=0, max=1, default=.7, update=refresh_materials)
    light_power: FloatProperty(name="灯光强度", min=0, soft_max=3, default=1, update=refresh_lights)
    backdrop: FloatVectorProperty(name="背景颜色", subtype='COLOR', size=3, min=0, max=1, default=(.9, .9, .9), update=refresh_backdrop)


def report_lines(op, lines):
    for text in lines:
        op.report({'INFO'}, text)


class SIMSTUDIO_OT_import(bpy.types.Operator, ImportHelper):
    bl_idname = "sim_studio.import_sim"
    bl_label = "导入 .glb 文件"
    bl_description = "导入 simripper 导出的 .glb，自动配好材质和布光"
    bl_options = {'REGISTER', 'UNDO'}

    filename_ext = ".glb"
    filter_glob: StringProperty(default="*.glb", options={'HIDDEN'})
    preset: EnumProperty(name="布光", items=[('NONE', "不布光", "只导入小人")] + studio.PRESET_ITEMS, default='CLEAN')

    def invoke(self, context, event):
        tool = extract.tool_path()
        folder = os.path.join(extract.export_folder(tool), "") if tool else ""
        if not self.filepath and os.path.isdir(folder):
            self.filepath = folder
        return super().invoke(context, event)

    def execute(self, context):
        if not os.path.isfile(self.filepath):
            self.report({'ERROR'}, "请选择一个 .glb 文件")
            return {'CANCELLED'}
        if context.object and context.object.mode != 'OBJECT':
            bpy.ops.object.mode_set(mode='OBJECT')
        before = set(bpy.data.objects)
        try:
            result = bpy.ops.import_scene.gltf(filepath=self.filepath, bone_heuristic='TEMPERANCE', disable_bone_shape=True)
        except RuntimeError as e:
            self.report({'ERROR'}, "导入失败：" + str(e))
            return {'CANCELLED'}
        new = [o for o in bpy.data.objects if o not in before]
        rig = next((o for o in new if o.type == 'ARMATURE'), None)
        if 'FINISHED' not in result or rig is None:
            self.report({'ERROR'}, "文件里没有小人骨架")
            return {'CANCELLED'}
        rig["sim_studio"] = True
        others = [o.location.x for o in context.scene.objects if o != rig and o.type == 'ARMATURE' and o.get("sim_studio") and abs(o.location.y) < .5]
        if others:      # stand next to the sims that are already there
            rig.location.x = max(others) + 1.1
        rig.data.display_type = 'STICK'

        count = materials.setup({s.material for o in new if o.type == 'MESH' for s in o.material_slots if s.material})
        materials.apply_sliders(context.scene.sim_studio)
        if count == 0:
            self.report({'WARNING'}, "这个文件没有材质标记，请用新版 simripper 重新导出；已按普通材质导入")
        bpy.ops.object.select_all(action='DESELECT')
        rig.select_set(True)
        context.view_layer.objects.active = rig
        if self.preset != 'NONE':
            hidden = studio.hide_default_scene(context.scene)
            studio.build(context, self.preset)
            studio.frame(context, 'HALF')
            studio.show_in_viewport(context)
            if hidden:
                self.report({'INFO'}, "已隐藏默认场景里的 " + "、".join(hidden))
        return {'FINISHED'}


class SIMSTUDIO_OT_light(bpy.types.Operator):
    bl_idname = "sim_studio.light"
    bl_label = "布光"
    bl_description = "换成这套布光（只替换 Sim Studio 自己的灯和背景）"
    bl_options = {'REGISTER', 'UNDO'}
    preset: EnumProperty(items=studio.PRESET_ITEMS)

    @classmethod
    def poll(cls, context):
        return studio.find_rig(context) is not None

    def execute(self, context):
        studio.build(context, self.preset)
        studio.show_in_viewport(context)
        return {'FINISHED'}


class SIMSTUDIO_OT_frame(bpy.types.Operator):
    bl_idname = "sim_studio.frame"
    bl_label = "取景"
    bl_description = "把镜头对准选中的小人"
    bl_options = {'REGISTER', 'UNDO'}
    shot: EnumProperty(items=studio.SHOT_ITEMS)

    @classmethod
    def poll(cls, context):
        return studio.find_rig(context) is not None

    def execute(self, context):
        studio.frame(context, self.shot)
        studio.show_in_viewport(context)
        return {'FINISHED'}


class SIMSTUDIO_OT_quality(bpy.types.Operator):
    bl_idname = "sim_studio.quality"
    bl_label = "渲染质量"
    bl_options = {'REGISTER', 'UNDO'}
    mode: EnumProperty(items=[('FAST', "快速", "EEVEE，适合调整"), ('FINAL', "成片", "Cycles，慢，但皮肤和阴影更真实")])

    @classmethod
    def description(cls, context, props):
        return "EEVEE，适合调整" if props.mode == 'FAST' else "Cycles，慢，但皮肤和阴影更真实"

    def execute(self, context):
        studio.set_quality(context.scene, self.mode)
        return {'FINISHED'}


class SIMSTUDIO_PT_panel(bpy.types.Panel):
    bl_label = "Sim Studio"
    bl_space_type = 'VIEW_3D'
    bl_region_type = 'UI'
    bl_category = "Sims"

    def draw(self, context):
        s, layout = context.scene.sim_studio, self.layout
        extract.draw(layout, context)
        if studio.find_rig(context) is None:
            return
        box = layout.box()
        box.label(text="韩系布光", icon='LIGHT_AREA')
        grid = box.grid_flow(columns=2, even_columns=True, align=True)
        for key, name, _ in studio.PRESET_ITEMS:
            grid.operator("sim_studio.light", text=name, depress=context.scene.get("sim_studio_preset") == key).preset = key
        box.prop(s, "light_power", slider=True)
        box.prop(s, "backdrop")
        box = layout.box()
        box.label(text="镜头", icon='CAMERA_DATA')
        row = box.row(align=True)
        for key, name, _ in studio.SHOT_ITEMS:
            row.operator("sim_studio.frame", text=name).shot = key
        box = layout.box()
        box.label(text="材质", icon='MATERIAL')
        col = box.column(align=True)
        for name in ("skin_glow", "skin_gloss", "eye_gloss", "hair_gloss", "hair_soft"):
            col.prop(s, name, slider=True)
        box = layout.box()
        box.label(text="渲染", icon='RENDER_STILL')
        row = box.row(align=True)
        final = context.scene.render.engine == 'CYCLES'
        row.operator("sim_studio.quality", text="快速", depress=not final).mode = 'FAST'
        row.operator("sim_studio.quality", text="成片", depress=final).mode = 'FINAL'
        box.operator("render.render", text="渲染图片", icon='RENDER_STILL')


def file_menu(self, context):
    self.layout.operator("sim_studio.import_sim", text="Sims 4 小人 (.glb)")


CLASSES = (SimStudioSettings, SIMSTUDIO_OT_import, SIMSTUDIO_OT_light, SIMSTUDIO_OT_frame, SIMSTUDIO_OT_quality, SIMSTUDIO_PT_panel) + extract.CLASSES


def register():
    for c in CLASSES:
        bpy.utils.register_class(c)
    bpy.types.Scene.sim_studio = PointerProperty(type=SimStudioSettings)
    bpy.types.WindowManager.sim_extract = PointerProperty(type=extract.SimExtractState)
    bpy.types.TOPBAR_MT_file_import.append(file_menu)


def unregister():
    bpy.types.TOPBAR_MT_file_import.remove(file_menu)
    extract.stop()
    del bpy.types.WindowManager.sim_extract
    del bpy.types.Scene.sim_studio
    for c in reversed(CLASSES):
        bpy.utils.unregister_class(c)
