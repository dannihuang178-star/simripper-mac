"""Picks a sim from a save game, runs the simripper tool in the background and imports the result."""
import json
import os
import queue
import re
import shutil
import subprocess
import threading

import bpy
from bpy.props import BoolProperty, CollectionProperty, EnumProperty, IntProperty, StringProperty

from . import studio

DEFAULT_TOOL = "~/Documents/Electronic Arts/SimRipperMac/simripper"         # built from source
BUNDLED_TOOL = os.path.join(os.path.dirname(__file__), "bin", "simripper")  # included in release downloads
OUTFITS = {"Everyday": "日常", "Formal": "正装", "Athletic": "运动", "Sleep": "睡衣", "Party": "派对", "Nude": "裸体", "Career": "职业",
           "Situation": "情境", "Uniform": "制服", "Swimwear": "泳装", "HotWeather": "炎热天气", "ColdWeather": "寒冷天气"}
AGES = {"Baby": "新生儿", "Infant": "婴儿", "Toddler": "幼儿", "Child": "儿童", "Teen": "青少年", "YoungAdult": "青年", "Adult": "成年", "Elder": "老年"}
SPECIES = {"Dog": "狗", "Cat": "猫", "LittleDog": "小型犬", "Fox": "狐狸", "Horse": "马"}

_saves, _outfits = [], []       # Blender does not keep the strings of dynamic enums alive
_job = None


# ---------------------------------------------------------------- the tool

def tool_path():
    prefs = bpy.context.preferences.addons.get(__package__)
    for path in (prefs.preferences.tool if prefs else "", DEFAULT_TOOL, BUNDLED_TOOL, shutil.which("simripper") or ""):
        path = os.path.abspath(os.path.expanduser(path)) if path else ""
        if path and os.path.isfile(path):
            return path
    return None


def export_folder(tool):
    """Next to a source build; the add-on's own folder is replaced by updates, so a bundled tool uses Documents."""
    if tool == BUNDLED_TOOL:
        return os.path.expanduser("~/Documents/Sim Studio")
    return os.path.join(os.path.dirname(os.path.realpath(tool)), "export")


class Job:
    """A running tool; its output is read on a thread so that Blender stays responsive."""

    def __init__(self, args):
        self.lines, self.errors, self.output, self.cancelled = queue.Queue(), [], [], False
        if args[0] == BUNDLED_TOOL and not os.access(BUNDLED_TOOL, os.X_OK):
            os.chmod(BUNDLED_TOOL, 0o755)       # unpacking a zip can drop the executable flag
        # Without a limit .NET lets temporary images pile up to 6 GB: 5 GB for HQ textures, else 3 GB.
        env = {**os.environ, "DOTNET_GCHeapHardLimit": "0x140000000" if "--hq" in args else "0xC0000000"}
        self.process = subprocess.Popen(args, env=env, stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, encoding="utf-8", errors="replace")
        self.threads = [threading.Thread(target=self._read, args=(self.process.stdout, self.lines.put), daemon=True),
                        threading.Thread(target=self._read, args=(self.process.stderr, self.errors.append), daemon=True)]
        for t in self.threads:
            t.start()

    @staticmethod
    def _read(stream, sink):
        for line in stream:
            sink(line.rstrip("\n"))

    def poll(self):
        """New output lines and whether the tool has finished."""
        done = self.process.poll() is not None and not any(t.is_alive() for t in self.threads)
        new = []
        while not self.lines.empty():
            new.append(self.lines.get())
        self.output += new
        return new, done

    def error(self):
        for line in self.errors:
            if line.startswith("Error: "):
                return line[7:]
        return self.errors[-1] if self.errors else f"导出工具异常退出（{self.process.returncode}）"

    def cancel(self):
        self.cancelled = True
        if self.process.poll() is None:
            self.process.terminate()


def stop():
    global _job
    if _job:
        _job.cancel()
        _job = None


# ---------------------------------------------------------------- state

def save_items(self, context):
    return _saves or [('NONE', "先点右边的刷新", "")]


def outfit_items(self, context):
    global _outfits
    sim = self.selected()
    names = json.loads(sim.outfits) if sim else []
    items = []
    for i, name in enumerate(names):
        base = name.rstrip("0123456789")
        items.append((str(i), OUTFITS.get(base, base) + name[len(base):] + ("（正在穿）" if i == sim.current else ""), "", i))
    if items != _outfits:
        _outfits = items
    return _outfits or [('0', "—", "", 0)]


def changed_save(self, context):
    if self.save and self.save != 'NONE' and not self.loading:
        bpy.ops.sim_studio.load('INVOKE_DEFAULT', what='SIMS')


def changed_sim(self, context):
    sim = self.selected()
    if sim and json.loads(sim.outfits):
        self.outfit = str(sim.current)


class SimEntry(bpy.types.PropertyGroup):
    # name (built in) is what the list searches
    sim_id: StringProperty()
    household: StringProperty()
    about: StringProperty()
    played: BoolProperty()
    outfits: StringProperty(default="[]")
    current: IntProperty()


class SimExtractState(bpy.types.PropertyGroup):
    save: EnumProperty(name="存档", items=save_items, update=changed_save)
    sims: CollectionProperty(type=SimEntry)
    index: IntProperty(update=changed_sim)
    outfit: EnumProperty(name="服装", items=outfit_items)
    everyone: BoolProperty(name="显示所有人", description="也列出不是你玩的家庭", default=False)
    mods: BoolProperty(name="带上 Mods", description="读取 Mods 文件夹里的 CC；关掉会快很多，但自定义内容会缺失", default=True)
    hq: BoolProperty(name="高清贴图", description="2048×4096 贴图，更慢也更占内存", default=False)
    preset: EnumProperty(name="布光", items=[('NONE', "不布光", "只导入小人")] + studio.PRESET_ITEMS, default='CLEAN')
    loading: BoolProperty()
    progress: bpy.props.FloatProperty(min=0, max=1)
    status: StringProperty()
    problem: StringProperty()

    def selected(self):
        return self.sims[self.index] if 0 <= self.index < len(self.sims) else None


def fill_saves(state, text):
    global _saves
    old = state.save
    _saves = [(s["file"], f'{s["name"] or os.path.basename(s["file"])}  {s["modified"][5:]}', s["file"], i) for i, s in enumerate(json.loads(text))]
    if _saves and old not in {s[0] for s in _saves}:
        state.loading = True        # the caller loads the sims itself
        state.save = _saves[0][0]
        state.loading = False
    return bool(_saves)


def fill_sims(state, text):
    keep = state.selected().sim_id if state.selected() else None
    state.sims.clear()
    data = sorted(json.loads(text), key=lambda s: (not s["played"], s["household"], s["name"]))
    for s in data:
        e = state.sims.add()
        e.name, e.sim_id, e.household, e.played = s["name"], s["id"], s["household"], s["played"]
        e.about = SPECIES.get(s["species"]) or AGES.get(s["age"], s["age"]) + {"Male": "男", "Female": "女"}.get(s["gender"], "")
        e.outfits, e.current = json.dumps(s["outfits"]), s["current"]
    if not any(s["played"] for s in data):
        state.everyone = True
    state.index = next((i for i, s in enumerate(data) if s["id"] == keep), 0)


# ---------------------------------------------------------------- operators

class Background:
    """Shared modal loop: starts a job, follows it with a timer and calls finish() at the end."""

    _timer = None

    def start(self, context, args):
        global _job
        state = context.window_manager.sim_extract
        state.problem = ""
        if _job:
            self.report({'WARNING'}, "上一个任务还没结束")
            return {'CANCELLED'}
        tool = tool_path()
        if tool is None:
            state.problem = "找不到 simripper，请在插件设置里选择它的位置"
            return {'CANCELLED'}
        try:
            _job = Job([tool] + args)
        except OSError as e:
            state.problem = f"无法运行 simripper：{e.strerror}"
            return {'CANCELLED'}
        self.job = _job
        self._timer = context.window_manager.event_timer_add(.2, window=context.window)
        context.window_manager.modal_handler_add(self)
        return {'RUNNING_MODAL'}

    def modal(self, context, event):
        global _job
        if event.type != 'TIMER':
            return {'PASS_THROUGH'}
        state = context.window_manager.sim_extract
        lines, done = self.job.poll()
        for line in lines:
            self.follow(state, line)
        self.tick(state)
        for window in context.window_manager.windows:
            for area in window.screen.areas:
                if area.type == 'VIEW_3D':
                    area.tag_redraw()
        if not done:
            return {'PASS_THROUGH'}
        context.window_manager.event_timer_remove(self._timer)
        if _job is self.job:
            _job = None
        state.status, state.progress = "", 0
        if self.job.cancelled:
            return {'CANCELLED'}
        if self.job.process.returncode != 0:
            state.problem = self.job.error()
            self.report({'ERROR'}, state.problem)
            return {'CANCELLED'}
        return self.finish(context, state)

    def follow(self, state, line):
        pass

    def tick(self, state):
        pass


class SIMSTUDIO_OT_load(Background, bpy.types.Operator):
    bl_idname = "sim_studio.load"
    bl_label = "刷新存档"
    bl_description = "重新读取存档和小人列表"
    what: EnumProperty(items=[('SAVES', "存档", ""), ('SIMS', "小人", "")], options={'HIDDEN'})

    def invoke(self, context, event):
        state = context.window_manager.sim_extract
        state.status = "正在读取存档…" if self.what == 'SAVES' else "正在读取小人…"
        result = self.start(context, ["saves", "--json"] if self.what == 'SAVES' else ["list", "--json", "--save", state.save])
        if 'CANCELLED' in result:
            state.status = ""
        return result

    def finish(self, context, state):
        text = "\n".join(self.job.output)
        text = text[text.find("["):]
        if self.what == 'SIMS':
            fill_sims(state, text)
        elif fill_saves(state, text):
            bpy.ops.sim_studio.load('INVOKE_DEFAULT', what='SIMS')
        else:
            state.problem = "没有找到存档"
        return {'FINISHED'}


class SIMSTUDIO_OT_extract(Background, bpy.types.Operator):
    bl_idname = "sim_studio.extract"
    bl_label = "导出并导入"
    bl_description = "从存档导出选中的小人和服装，完成后自动导入 Blender"

    # Rough share of the time each stage takes; the bar creeps towards the next one in between.
    STAGES = [("indexed", .1, .72, "正在组装小人…"), ("Sim assembled", .78, .9, "正在写入模型…")]

    @classmethod
    def poll(cls, context):
        state = context.window_manager.sim_extract
        return _job is None and state.selected() is not None

    def invoke(self, context, event):
        state = context.window_manager.sim_extract
        sim, tool = state.selected(), tool_path()
        self.limit, self.path = .08, None
        self.preset = state.preset
        folder = export_folder(tool) if tool else ""
        args = ["export", sim.sim_id, "--save", state.save, "--outfit", state.outfit, "--out", folder]
        if state.hq:
            args.append("--hq")
        if not state.mods:
            args.append("--no-mods")
        state.progress = 0
        state.status = "正在读取游戏文件和 Mods…" if state.mods else "正在读取游戏文件…"
        result = self.start(context, args)
        if 'CANCELLED' in result:
            state.status = ""
        return result

    def follow(self, state, line):
        for key, at, limit, text in self.STAGES:
            if key in line:
                state.progress, self.limit, state.status = at, limit, text
        found = re.search(r"Saved (.+\.glb)$", line)
        if found:
            self.path = found[1]

    def tick(self, state):
        state.progress += (self.limit - state.progress) * .012

    def finish(self, context, state):
        if not self.path or not os.path.isfile(self.path):
            state.problem = "导出工具没有生成文件"
            return {'CANCELLED'}
        try:
            return bpy.ops.sim_studio.import_sim('EXEC_DEFAULT', filepath=self.path, preset=self.preset)
        except RuntimeError as e:
            state.problem = str(e).strip()
            return {'CANCELLED'}


class SIMSTUDIO_OT_cancel(bpy.types.Operator):
    bl_idname = "sim_studio.cancel"
    bl_label = "取消"
    bl_description = "停止正在进行的导出"

    def execute(self, context):
        if _job:
            _job.cancel()
        return {'FINISHED'}


# ---------------------------------------------------------------- panel

class SIMSTUDIO_UL_sims(bpy.types.UIList):
    def draw_item(self, context, layout, data, item, icon, active_data, active_property, index=0, flt_flag=0):
        row = layout.row()
        row.label(text=item.name or "（没有名字）", icon='ARMATURE_DATA' if item.played else 'BLANK1')
        sub = row.row()
        sub.alignment = 'RIGHT'
        sub.enabled = False
        sub.label(text=item.about)

    def filter_items(self, context, data, prop):
        sims, want = getattr(data, prop), self.filter_name.strip().lower()
        flags = [self.bitflag_filter_item if (data.everyone or s.played or want) and (want in s.name.lower() or want in s.household.lower()) else 0 for s in sims]
        return flags, []


class SimStudioPreferences(bpy.types.AddonPreferences):
    bl_idname = __package__
    tool: StringProperty(name="simripper 位置", description="SimRipperMac 文件夹里名为 simripper 的文件；留空则自动查找", subtype='FILE_PATH')

    def draw(self, context):
        self.layout.prop(self, "tool")
        found = tool_path()
        self.layout.label(text="当前使用：" + found if found else "还没找到 simripper", icon='CHECKMARK' if found else 'ERROR')


def draw(layout, context):
    state = context.window_manager.sim_extract
    box = layout.box()
    box.label(text="从存档导入", icon='USER')
    busy = _job is not None
    col = box.column()
    col.enabled = not busy
    row = col.row(align=True)
    row.prop(state, "save", text="")
    row.operator("sim_studio.load", text="", icon='FILE_REFRESH').what = 'SAVES'
    if state.sims:
        col.template_list("SIMSTUDIO_UL_sims", "", state, "sims", state, "index", rows=5)
        col.prop(state, "everyone")
        col.prop(state, "outfit")
        col.prop(state, "preset")
        row = col.row()
        row.prop(state, "mods")
        row.prop(state, "hq")
    if busy:
        row = box.row(align=True)
        if state.progress > 0:
            row.progress(factor=state.progress, text=state.status)
        else:
            row.label(text=state.status, icon='TIME')
        row.operator("sim_studio.cancel", text="", icon='X')
    elif state.sims:
        row = box.row()
        row.scale_y = 1.6
        row.operator("sim_studio.extract", icon='IMPORT')
    if state.problem:
        col = box.column(align=True)
        col.alert = True
        text = state.problem
        for i in range(0, min(len(text), 120), 24):
            col.label(text=text[i:i + 24], icon='ERROR' if i == 0 else 'BLANK1')
        if tool_path() is None:
            col.operator("preferences.addon_show", text="打开插件设置").module = __package__
    layout.operator("sim_studio.import_sim", icon='FILE_FOLDER')


CLASSES = (SimEntry, SimExtractState, SimStudioPreferences, SIMSTUDIO_OT_load, SIMSTUDIO_OT_extract, SIMSTUDIO_OT_cancel, SIMSTUDIO_UL_sims)
