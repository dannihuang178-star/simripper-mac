"""Turns the plain glTF materials of a sim into skin, eye, mouth and hair shaders."""
import bpy

ROLES = {"skin", "eyes", "mouth", "hair", "fur", "glass"}


def principled(mat):
    return next((n for n in mat.node_tree.nodes if n.type == 'BSDF_PRINCIPLED'), None)


def texture_behind(socket):
    """The image node that feeds a socket, looking through helper nodes."""
    todo, seen = [link.from_node for link in socket.links], set()
    while todo:
        n = todo.pop(0)
        if n in seen:
            continue
        seen.add(n)
        if n.type == 'TEX_IMAGE':
            return n
        todo += [link.from_node for i in n.inputs for link in i.links]
    return None


class Builder:
    """Adds nodes in a column left of the shader."""

    def __init__(self, mat, bsdf):
        self.tree, self.bsdf, self.y = mat.node_tree, bsdf, bsdf.location.y - 500

    def math(self, op, a, b, name=None, clamp=False):
        n = self.tree.nodes.new('ShaderNodeMath')
        n.operation, n.use_clamp = op, clamp
        n.location = (self.bsdf.location.x - 220, self.y)
        self.y -= 180
        if name:
            n.name = n.label = name
        for socket, v in zip(n.inputs, (a, b)):
            if isinstance(v, (int, float)):
                socket.default_value = v
            else:
                self.tree.links.new(v, socket)
        return n.outputs[0]

    def set(self, socket, value):
        s = self.bsdf.inputs[socket]
        for link in list(s.links):
            self.tree.links.remove(link)
        if isinstance(value, bpy.types.NodeSocket):
            self.tree.links.new(value, s)
        else:
            s.default_value = value


def setup(mats):
    """Upgrades every material that simripper tagged; returns how many were changed."""
    done = 0
    for mat in mats:
        role, bsdf = mat.get("sim_role"), principled(mat)
        if role not in ROLES or bsdf is None or mat.get("sim_studio"):
            continue
        BUILDERS[role](mat, Builder(mat, bsdf))
        mat["sim_studio"] = True
        done += 1
    return done


def split(b):
    """Red is the bare skin mask, green the roughness."""
    tex = texture_behind(b.bsdf.inputs['Roughness'])
    if tex is None:
        return 1.0, .6
    n = b.tree.nodes.new('ShaderNodeSeparateColor')
    n.location = (b.bsdf.location.x - 420, b.y)
    b.tree.links.new(tex.outputs['Color'], n.inputs[0])
    return n.outputs['Red'], n.outputs['Green']


def skin(mat, b):
    mask, rough = split(b)
    # Skin is smoother than the game's map says; clothes keep theirs.
    drop = b.math('MULTIPLY', mask, .3, "sim_skin_smooth")
    b.set('Roughness', b.math('SUBTRACT', rough, drop, clamp=True))
    b.bsdf.subsurface_method = 'RANDOM_WALK_SKIN'
    b.set('Subsurface Weight', b.math('MULTIPLY', mask, .3, "sim_skin_glow"))
    b.set('Subsurface Radius', (1, .35, .2))
    b.set('Subsurface Scale', .008)
    b.set('Coat Weight', b.math('MULTIPLY', mask, .1, "sim_skin_coat"))
    b.set('Coat Roughness', .3)
    b.set('Specular IOR Level', .4)


def eyes(mat, b):
    b.set('Roughness', .35)
    b.set('Specular IOR Level', .4)
    b.set('Coat Weight', 1)
    b.set('Coat Roughness', .03)
    b.set('Coat IOR', 1.38)


def mouth(mat, b):
    b.set('Roughness', .35)
    b.set('Coat Weight', .4)
    b.set('Coat Roughness', .15)


def hair(mat, b):
    tex = texture_behind(b.bsdf.inputs['Base Color'])
    if tex is not None:
        # Slide between a hard cut-out and the painted, soft strand edges.
        alpha = tex.outputs['Alpha']
        steep = b.math('MULTIPLY', b.math('SUBTRACT', alpha, .4, "sim_hair_shift"), 2, "sim_hair_steep")
        b.set('Alpha', b.math('ADD', steep, .4, "sim_hair_back", clamp=True))
    mat.surface_render_method = 'DITHERED'
    _, rough = split(b)
    b.set('Roughness', b.math('MULTIPLY', rough, .7, "sim_hair_rough", clamp=True))
    b.set('Specular IOR Level', .3)


def plain(mat, b):
    pass


BUILDERS = {"skin": skin, "eyes": eyes, "mouth": mouth, "hair": hair, "fur": plain, "glass": plain}


def apply_sliders(s):
    soft = 1 + (1 - s.hair_soft) * 9
    factors = {
        "sim_skin_glow": s.skin_glow * .6, "sim_skin_smooth": .15 + s.skin_gloss * .4, "sim_skin_coat": s.skin_gloss * .35,
        "sim_hair_rough": 1 - s.hair_gloss * .65, "sim_hair_steep": soft,
    }
    for mat in bpy.data.materials:
        if not mat.get("sim_studio"):
            continue
        for name, value in factors.items():
            node = mat.node_tree.nodes.get(name)
            if node:
                node.inputs[1].default_value = value
        if mat.get("sim_role") == "eyes":
            principled(mat).inputs['Coat Weight'].default_value = s.eye_gloss
