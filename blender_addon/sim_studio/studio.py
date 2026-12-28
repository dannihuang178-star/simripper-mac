"""Photo studio around a sim: light presets, a seamless backdrop and camera framing."""
import math

import bpy
from mathutils import Matrix, Vector

NAME = "Sim Studio"

# Positions are metres from the face: x to the camera's right, y away from the camera, z up.
# Each light: name, position, (width, height), watts, colour temperature or RGB.
PRESETS = {
    'CLEAN': dict(
        name="奶白清透", hint="正面大柔光加下方补光，白背景，适合妆容和写真", backdrop=(.86, .85, .84), world=(.95, .97, 1), ambient=.35,
        lights=[("主光", (.45, -1.7, .85), (1.4, 1.4), 48, 5900), ("下补光", (-.1, -1.3, -.75), (1.2, .7), 15, 5900),
                ("发光", (-.6, 1.0, 1.1), (.8, .8), 8, 6200), ("背景光", (0, .2, 2.4), (3, .6), 60, 6000)]),
    'WINDOW': dict(
        name="窗边侧光", hint="一侧大窗光，暖灰背景，安静有氛围", backdrop=(.36, .32, .285), world=(1, .93, .86), ambient=.12,
        lights=[("窗光", (-1.7, -.9, .45), (1.1, 1.9), 62, 5400), ("反光板", (1.6, -1.1, -.1), (1, 1.4), 7, 5000),
                ("发光", (.8, 1.1, .9), (.5, .8), 9, 5000)]),
    'ID': dict(
        name="韩式证件照", hint="左右对称的柔光，淡蓝灰背景", backdrop=(.5, .6, .7), world=(1, 1, 1), ambient=.3,
        lights=[("左柔光", (-1.15, -1.5, .55), (1.1, 1.1), 27, 5700), ("右柔光", (1.15, -1.5, .55), (1.1, 1.1), 21, 5700),
                ("下补光", (0, -1.1, -.75), (1, .5), 5, 5600), ("背景光", (0, 1.0, -.9), (.8, .3), 16, 5600)]),
    'IDOL': dict(
        name="粉调爱豆", hint="粉色背景，两侧彩色轮廓光", backdrop=(.9, .6, .66), world=(1, .9, .93), ambient=.35,
        lights=[("主光", (.25, -1.7, .75), (1.2, 1.2), 46, 5900), ("下补光", (0, -1.2, -.8), (1, .5), 11, 5800),
                ("粉轮廓光", (-1.2, .9, .4), (.4, 1.4), 38, (1, .35, .55)), ("紫轮廓光", (1.2, .9, .4), (.4, 1.4), 38, (.5, .5, 1))]),
}
PRESET_ITEMS = [(k, p["name"], p["hint"]) for k, p in PRESETS.items()]
SHOT_ITEMS = [('FACE', "特写", "脸部特写"), ('HALF', "半身", "头到腰"), ('FULL', "全身", "从头到脚")]


def find_rig(context):
    """The selected sim, or else the one most recently imported."""
    o = context.object
    while o is not None:
        if o.get("sim_studio"):
            return o
        o = o.parent
    rigs = [r for r in context.scene.objects if r.type == 'ARMATURE' and r.get("sim_studio")]
    return rigs[-1] if rigs else None


def measure(context, rig):
    """Studio space (rig location, turned by its heading), face centre, head height and full height of the sim."""
    context.view_layer.update()
    base = Matrix.Translation(rig.matrix_world.translation) @ Matrix.Rotation(rig.matrix_world.to_euler().z, 4, 'Z')
    inverse, graph = base.inverted(), context.evaluated_depsgraph_get()
    body, head = [], []
    for o in rig.children_recursive:
        if o.type == 'MESH':
            e = o.evaluated_get(graph)
            points = [inverse @ e.matrix_world @ Vector(c) for c in e.bound_box]
            body += points
            if o.data.name.split('.')[0] == "Head":
                head += points
    top = max((p.z for p in body), default=1.8)
    size = max(p.z for p in head) - min(p.z for p in head) if head else 0
    eyes = [rig.pose.bones.get(n) for n in ("b__L_Eye__", "b__R_Eye__")]
    if None in eyes:
        size = size or top * .13
        return base, Vector((0, 0, top - size * .55)), size, top
    left, right = (inverse @ rig.matrix_world @ e.head for e in eyes)
    if not size:        # some hats and costumes replace the head mesh, so judge by the distance between the eyes
        size = (left - right).length * (3.7 if top > .8 else 2.1)
    face = (left + right) / 2
    face.z -= size * .07
    return base, face, size, top


def collection(scene):
    c = bpy.data.collections.get(NAME)
    if c is None:
        c = bpy.data.collections.new(NAME)
    if c.name not in scene.collection.children:
        scene.collection.children.link(c)
    return c


def look_at(position, target):
    return (Vector(target) - Vector(position)).to_track_quat('-Z', 'Y').to_matrix().to_4x4()


def clear(col):
    """Removes the studio's own lights and backdrop; the camera and anything the user added stay."""
    for o in list(col.objects):
        if o.get("sim_studio_part"):
            data, kind = o.data, o.type
            bpy.data.objects.remove(o)
            if data and data.users == 0:
                (bpy.data.lights if kind == 'LIGHT' else bpy.data.meshes).remove(data)


def add_backdrop(col, base, face, color):
    """A sheet that runs along the floor and curves up behind the sim."""
    back, radius, width, top = face.y + 1.9, .9, 7, 5
    profile = [(-9, 0), (back - radius, 0)]
    profile += [(back - radius + radius * math.sin(a), radius - radius * math.cos(a)) for a in (math.pi / 2 * i / 12 for i in range(1, 13))]
    profile.append((back, top))
    verts = [(x, y, z) for y, z in profile for x in (-width, width)]
    faces = [(i, i + 1, i + 3, i + 2) for i in range(0, len(verts) - 2, 2)]
    mesh = bpy.data.meshes.new(NAME + " 背景")
    mesh.from_pydata(verts, [], faces)
    mesh.shade_smooth()
    mat = bpy.data.materials.get(NAME + " 背景")
    if mat is None:
        mat = bpy.data.materials.new(NAME + " 背景")
        if mat.node_tree is None:
            mat.use_nodes = True
    mat.diffuse_color = (*color, 1)
    shader = next(n for n in mat.node_tree.nodes if n.type == 'BSDF_PRINCIPLED')
    shader.inputs['Base Color'].default_value = (*color, 1)
    shader.inputs['Roughness'].default_value = 1
    shader.inputs['Specular IOR Level'].default_value = 0
    mesh.materials.append(mat)
    o = bpy.data.objects.new(NAME + " 背景", mesh)
    o.matrix_world = base
    o["sim_studio_part"] = True
    o.hide_select = True
    col.objects.link(o)


def build(context, key):
    scene, preset = context.scene, PRESETS[key]
    rig = find_rig(context)
    base, face, _, height = measure(context, rig)
    col = collection(scene)
    clear(col)
    # Smaller sims get a proportionally smaller set, so the softness of the light stays the same.
    scale = min(1.15, max(.35, height / 1.85))
    for name, pos, size, watts, color in preset["lights"]:
        data = bpy.data.lights.new(name, 'AREA')
        data.shape = 'RECTANGLE'
        data.size, data.size_y = size[0] * scale, size[1] * scale
        data["sim_studio_watts"] = watts * scale * scale
        if isinstance(color, (int, float)):
            data.use_temperature, data.temperature = True, color
        else:
            data.color = color
        if pos[1] > 0 and name != "背景光":
            data.spread = math.radians(75)      # keeps back lights off the backdrop
        o = bpy.data.objects.new(name, data)
        o["sim_studio_part"] = True
        o.visible_camera = False
        at = face + Vector(pos) * scale
        at.z = max(at.z, .1)
        target = Vector((face.x, face.y + 1.8, face.z)) if name == "背景光" else face
        o.matrix_world = base @ Matrix.Translation(at) @ look_at(at, target)
        col.objects.link(o)
    add_backdrop(col, base, face, preset["backdrop"])

    world = bpy.data.worlds.get(NAME) or bpy.data.worlds.new(NAME)
    if world.node_tree is None:
        world.use_nodes = True
    sky = next(n for n in world.node_tree.nodes if n.type == 'BACKGROUND')
    sky.inputs['Color'].default_value = (*preset["world"], 1)
    sky.inputs['Strength'].default_value = preset["ambient"]
    scene.world = world
    scene.view_settings.view_transform = 'Khronos PBR Neutral'
    scene["sim_studio_preset"] = key
    scene.sim_studio.backdrop = preset["backdrop"]
    apply_power(scene.sim_studio.light_power)
    set_quality(scene, 'FINAL' if scene.render.engine == 'CYCLES' else 'FAST')


def apply_power(power):
    for light in bpy.data.lights:
        if "sim_studio_watts" in light:
            light.energy = light["sim_studio_watts"] * power


def apply_backdrop(color):
    mat = bpy.data.materials.get(NAME + " 背景")
    if mat:
        mat.diffuse_color = (*color, 1)
        next(n for n in mat.node_tree.nodes if n.type == 'BSDF_PRINCIPLED').inputs['Base Color'].default_value = (*color, 1)


def frame(context, shot):
    scene, rig = context.scene, find_rig(context)
    base, face, head, height = measure(context, rig)
    col = collection(scene)
    cam = bpy.data.objects.get(NAME + " 镜头")
    if cam is None:
        cam = bpy.data.objects.new(NAME + " 镜头", bpy.data.cameras.new(NAME + " 镜头"))
    if cam.name not in col.objects:
        col.objects.link(cam)
    lens = cam.data
    lens.sensor_fit, lens.sensor_height, lens.lens = 'VERTICAL', 36, 85
    if shot == 'FACE':
        middle, span = face.z + .04 * head, 1.95 * head
    elif shot == 'HALF':
        middle, span = face.z - head, 4.1 * head
    else:
        middle, span = height * .5, height * 1.16
    distance = span * lens.lens / lens.sensor_height
    at, target = Vector((face.x, face.y - distance, middle)), Vector((face.x, face.y, middle))
    cam.matrix_world = base @ Matrix.Translation(at) @ look_at(at, target)
    lens.clip_start = .01
    lens.dof.use_dof = shot != 'FULL'
    lens.dof.focus_distance = distance
    # The camera moves closer to smaller heads, which would blur more; stop down to match.
    lens.dof.aperture_fstop = (5.6 if shot == 'FACE' else 4) * max(1, .24 / head)
    scene.camera = cam
    scene.render.resolution_x, scene.render.resolution_y, scene.render.resolution_percentage = 1600, 2000, 100


def set_quality(scene, mode):
    if mode == 'FAST':
        scene.render.engine = 'BLENDER_EEVEE'
        scene.eevee.taa_render_samples = 64
        scene.eevee.use_shadow_jitter_viewport = True
        scene.eevee.shadow_ray_count = 2
        return
    scene.render.engine = 'CYCLES'
    scene.cycles.samples = 128
    scene.cycles.use_denoising = True
    scene.cycles.transparent_max_bounces = 32       # many layers of hair strands


def hide_default_scene(scene):
    """Hides the untouched start-up cube, light and camera, which would end up inside the sim."""
    cube = scene.objects.get("Cube")
    if cube is None or cube.type != 'MESH' or len(cube.data.vertices) != 8 or cube.matrix_world != Matrix.Identity(4):
        return []
    hidden = []
    for name in ("Cube", "Light"):
        o = scene.objects.get(name)
        if o and not o.hide_render:
            o.hide_render = True
            o.hide_set(True)
            hidden.append(name)
    return hidden


def show_in_viewport(context):
    for window in context.window_manager.windows:
        for area in window.screen.areas:
            if area.type == 'VIEW_3D':
                area.spaces.active.shading.type = 'RENDERED'
                area.spaces.active.region_3d.view_perspective = 'CAMERA'
