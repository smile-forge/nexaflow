# 3D Model viewer

Opens a 3D model file and lets you turn it, and says what the file holds.

---

## Opening a model

- Double-click a model in the [File System](help:FileSystem) page. STL, OBJ, glTF, FBX, 3MF, Collada and the rest are mapped here; **As 3D Model** is in the file menu too.
- Mesh formats STL, OBJ, 3DS and PLY open, and an OBJ picks up the companion .mtl beside it.
- glTF and GLB open with the whole scene graph evaluated — every node transform applied, every instanced part repeated — and the triangles grouped one mesh per material.
- FBX, 3MF, AMF, Collada, Blender, DirectX, X3D, DXF, LightWave and some fifty extensions in all open too. Faces are triangulated and given normals where the file has none, smooth across gentle bends and sharp at hard edges.
- A model inside an archive or a disk image opens like one on disk.
- The file is read in the background, so the rest of Nexaflow stays responsive.
- Each model opens in [a tab of its own](locate:TabItem_Model3D), named after the file. A multi-file selection opens the first.

## Moving the camera

- Drag with either mouse button to turn the model on its turntable. Shift-drag or middle-drag slides it, Ctrl-drag zooms, and the wheel zooms toward the pointer.
- Alt + right-drag spins the model about the green axis.
- With [the stage](locate:Model3D_Stage) focused, the arrow keys turn the model, Shift with an arrow slides it, + and − zoom and Home glides back to the opening view. Ctrl + and Ctrl − zoom from anywhere on the page, and Ctrl+0 glides home.
- [The view cube](locate:Model3D_ViewCube) in the corner turns with the model. Click one of its faces to glide round and look at the model straight from that side. The axes in the other corner show X red, Y green and Z blue.
- The model opens framed to fill the stage. A glTF that carries a camera opens from that viewpoint instead.
- [Reset view](locate:Model3D_ResetView) glides back to the opening view — the authored one, or the opening framing.

## Wireframe

[The Wireframe switch](locate:Model3D_Wireframe) draws the model as edges only, every triangle where it sits in the scene. The edges are built the first time you ask and kept after that.

Try it: [go wireframe, orbit into the model, then jump home](locate:Model3D_Wireframe,Model3D_ResetView).

## Colours

- Where a file leaves its untextured materials uncoloured, or gives them all the same grey, each one is painted a distinct colour from your theme's swatch palette.
- Where every untextured material already carries a colour of its own, the file's colours are kept as authored.
- A textured material is never re-tinted. Its picture is drawn where the file holds one or points to one beside it: an OBJ's map in its .mtl, a glTF's base-colour texture, an FBX's embedded or neighbouring picture. Pictures stored in GPU formats (DDS, KTX2) show as the material's colour.

## What the file holds

- The footer names the format and counts triangles, vertices and meshes, gives the model's size along X, Y and Z in its own units, and the file size.
- The inspector lists every material — its name where the file gives one, a colour swatch, the hex value and any texture it names. It opens by itself when there is something to show, and [the Inspector switch](locate:Model3D_InspectorToggle) hides it.
- Animations, cameras, lights, skeletal rigs and the rest of PBR shading are counted and listed but not drawn. A rigged character is shown in its bind pose, and says so.
- A file that cannot be opened, or that parses but holds no mesh, says so in the middle of the stage.
- The stage is drawn on the graphics card. On a display that offers none, the stage says so, and the footer and the inspector still describe the file.

## With the assistant

Ask in [the AI bar](locate:AiInputBox).

- It knows the model's name and format, its triangle, vertex, mesh and material counts, its size, whether it is solid or wireframe, and what is not rendered.
- It can take a picture of the stage, move the camera — orbit, roll, zoom, pan, reset — and switch wireframe on or off, so it can turn the model over to answer a question about the underside or the back. Its moves are the camera you see: turn the model yourself and it sees what you see.
- It can give the exact counts, the size, the full material list and everything not rendered.
- None of these touch the file, so none of them needs your approval.
