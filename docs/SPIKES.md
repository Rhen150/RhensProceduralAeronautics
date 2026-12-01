# Spikes for the procedural wing (SPEC 9), read in KSA 2026.11.16.5901

Read on 2026-11-23 in the decompiled source (`KSA_Modding/reference/ksa-game-assemblies/current/src`)
and in the owner's Airships mod (`KSA_Modding/Airships/src/Airships/Ksa/ProcWing.cs`), which already
builds a wing's mesh while the game runs. 2026.11.16.5901 is the newest build (KSA wiki version
history, checked the same day), and it is the one with the panel aerodynamics SPEC 2.1 describes.
Nothing here has run in the game yet for ProcAeroParts.

## Runtime meshes (S6 and the method)

KSA keeps every part mesh in one vertex buffer sized at load (`DeviceMeshInterleaved.Shared.BuildBuffers`),
so geometry cannot be added later. The Airships method still holds:

- The mesh atlas ships spare "slot" meshes (plain grids). A wing borrows one.
- Vertices and indices are rewritten in place: `MeshReference.HostMesh.GetVertexSpan<T>(MeshAttribute.Position | Normal | Uv0)`,
  `IndexBuffer.ToSpan<int>()` (glTF indices always load as int), then `DeviceMeshInterleaved.Bind()`
  and `IndexCount = n`. The upload is synchronous. Spare vertices are set to vertex 0, spare indices to 0.
- Picking and bounds read `PositionsCompare[0]`, `BoundsCenter`, `BoundsRadius`, `BoundingSphereRadius`:
  rebuild them with the mesh.
- The wing's sub-part is pointed at a `PartModel` for the slot: `PartModel.Get(template)` with a new
  `PartModelModule.Template` (a new `Key` makes a new PartModel; `Mesh` is a `DataReference<MeshReference>`
  whose `Value` can be set at runtime).
- Hooks: a prefix on `PartTree.UpdateRenderData(ref readonly double4x4, bool, IViewport, int)` and
  StarMap's after-frame callback.

**One fault to fix (worked out from the code, not seen in the game):** in 5901 a part tree draws from
batches grouped by PartModel, rebuilt only when membership is dirty (`PartTreeRenderData.EnsureBuilt`).
Assigning `module.PartModel` does not mark it. After every swap call
`part.Tree.RenderData.InvalidateMembership()` (public). Airships does not, and its procedural wing has
not been tried on 5901.

Unknown until tried: the ray-tracing structure after an in-place rewrite, and a possible one-frame
glitch from writing the shared buffer while a frame is in flight.

## Colliders (S2)

- A part's `ColliderModule`s come from its template; the template object is shared by every instance.
  The stock path scales a collider uniformly only (`ScaleFactors` takes the largest axis).
- Physics contact uses `ColliderModule.Handle`. Airships swaps in its own Bepu box sized from the wing's
  planform, in a prefix on `ColliderModule.SetScale`, reaching `_scale`, `_template` and
  `ReleaseOwnedShape` by reflection. All of those still exist under the same names.
- Picking rays (`RayCastEgo`) and the aero mesh ignore `Handle` and use the template at uniform scale.

## Aero ownership (S3)

`AeroMeshSource.Gather(PartTree)` adds every collider with
`AeroShapeSetBuilder.TryAdd(ColliderTemplate template, float scale, Quaternion, Vector3, int sourcePartIndex)`.
A prefix on `TryAdd` that returns false for the wing part's own `ColliderTemplate` objects (by
reference) keeps the wing out of KSA's aero mesh: `Gather` is its only caller and it keeps no state.
Still to confirm in the game: a part named in the source with no shapes does not upset later stages.

Because the aero mesh never sees a resized collider, leaving a wing to KSA would model a wrong-sized
box. Owning the wing's forces (SPEC 6.1) is the only consistent choice.

## Symmetry (S8)

- Rotation only. Modes are 1, 2, 3, 4, 6, 8 copies about the snap part's +X axis
  (`VehicleEditor.CreateRadialCopies`); there is no reflection mode.
- A copy takes its source's Scale when created, so it starts as the same shape, not the mirror image.
  The editor panel must set the Mirrored bit on every second copy of a 2-fold pair itself.
- The Scale gizmo sets a uniform, clamped Scale on the part and its copies
  (`VehicleEditor.UpdateSelectedScale`): it would wipe a shape packed into Scale. The part window's
  own scale fields change only the selected part. The wing must refuse or undo both.
- The panel applies a shape to copies by walking `part.SymmetryLink.Symmetries[*].Parts`, then
  `RefreshScaleAndReposition()` on each and `Tree.RefreshStaticMass()`.

## Editor access

`Program.Editor?.Selected` is the selected part. The Airships panel draws from StarMap's after-GUI
callback. It records no undo step; the game's own edits call `SyncHistoryBeforeEdit` and
`MarkHistoryStep`.

## Step 1 built: a wing reshaped in the editor (2026-11-23)

- Part `ProcAeroParts_Wing` (Structural tab), sub-parts `ProcAeroParts_Wing_Panel` and
  `ProcAeroParts_Wing_Surface`; files from `tools/gen_wing_assets.py` (a glb written directly, 24 slots
  of 768 vertices and 24 of 256, and a plain grey skin).
- `src/ProcAeroParts.Ksa/Ksa/WingParts.cs`: slots, upload, the draw hook, with the
  `InvalidateMembership` call. `WingPanelUi.cs`: the editor sliders, NACA digits and presets, the
  built-in surface, and the Mirrored flip for the other wing of a two-fold pair.
- In-game check `tools/scenario_ksa.sh WingTest1` PASSES: a wing given NACA 4412 with a surface draws
  its panel from `WingSlot_L00` (bounds radius 2.71 m for a 5 m span, 2 m chord) and its surface from
  `WingSlot_M00`, and the shape reads back from the part's Scale. This proves the meshes are uploaded
  and bound. It does not prove how they look: nobody has seen the wing yet.

Not built yet: the collider sized to the wing, keeping the wing out of KSA's aero mesh, the mod's own
lift and drag, moving the surface, mass from the shape, a guard against KSA's scale tool, undo steps.

## How KSP mirrors, and what the wing copies from it (2026-11-23)

Read in the owner's decompile of KSP 1 (`KSA_Modding/work/mirroring-research`: `KSP.EditorLogic.cs`
`UpdateSymmetry` and `UpdateChildMirrorSymmetry`, `KSP.Part.cs` `updateMirroring` and `SetMirror`;
the files are UTF-16).

- **One plane, fixed to the root part.** The copy's place and axes are worked out in the root part's
  frame with the root's own X negated: the plane holds the root's up (its long axis) and forward.
- **Through the first ancestor that is not a symmetry copy** (`FirstNonSymmetricalParentFrom(partParent)`):
  `new = anchor + (v - v3) + Rot180(about root.forward) * v3`, with `v = position - anchor` and `v3`
  its part square to the root's up. That is the reflection of `v` in the plane.
- **Rotation:** the part's up and forward are reflected and the copy is `LookRotation(forward', up')`.
  The third axis then comes out negated, which keeps the result a proper rotation.
- **The model is flipped** for parts that name a `mirrorRefAxis`: `updateMirroring` compares the part's
  `mirrorAxis` with the vessel's and `SetMirror` scales the model by -1 on that axis (and the attach
  nodes with it); `isMirrored` records it. Parts without a `mirrorRefAxis` are only turned.
- **Children follow** (`UpdateChildMirrorSymmetry`): every child of the mirrored part is placed the same
  way about the same anchor, recursively.
- A surface-attached copy whose attach node points along X gets a further half turn about its up,
  unless a module (`ModuleMirrorPlacement.OnWillBeMirrored`) already changed the rotation.

`WingPanelUi.MirrorPair` now does the first four in the craft's frame: plane fixed to the root, through
the first non-symmetric ancestor, axes reflected with the wing's own Z flipped, and the Mirrored bit as
the model flip. KSA's root has its long axis on +X and no fixed side axis, so the side (Y or Z) is
taken once from where the wing sits and kept, with a Swap button in the wing window. Not done:
children of a mirrored wing (gear on a wing still gets KSA's plain half turn), and anything while the
wing window is closed.

Later the same day: a full part's `PositionParentAsmb` and `Asmb2ParentAsmb` are already in the
craft's frame (`Part.PositionVehicleAsmb` returns `PositionParentAsmb` for anything that is not a
sub-part), so `MirrorOne` writes craft-frame values directly, with the plane's normal taken from the
root part's Y or Z. Parts attached to a mirrored wing now follow (`MirrorOne` recurses over
`TreeChildren`, matched in order): a wing child has its Z flipped and its Mirrored bit toggled, any
other part has its Y flipped (turned, since its mesh cannot be reflected). Unverified by eye.

## Found while the owner tried the wing (2026-11-23)

- **Saves round to four decimals.** `NaNFilteringXmlWriter` (every craft and game save) rounds each
  number, so a shape packed into Scale in steps of 1e-12 was lost on any save. `WingSaveHook.cs` lets
  numbers in `WingCodec.InBand` (just above 1) through in full; `WingCodec.LooksRounded` makes a Scale
  that was already rounded read as "never shaped". `tools/scenario_ksa.sh WingTest1` now saves the
  craft and decodes the wing's Scale from `vehicle.xml`: PASS, e.g. `1.001612088197`.
  The Airships procedural wing has the same fault on 5901.
- **Selecting a wing moved it.** The panel called `RefreshScaleAndReposition`, which re-seats a part on
  its surface mount as if it had been resized. `WingParts.Refresh` now calls `RefreshScale` and
  `UpdateBounds` only.
- **Crash tolerance.** KSA breaks a part when contact pressure passes `CrashTolerance` (Pa, a `Part`
  attribute); unauthored it is 9 MPa times the part's density over 330 kg/m3
  (`PartStructuralLimits.DeriveCrashTolerance`). Gear pods (about 3 MPa) and wings (about 1 MPa) came
  out among the weakest parts. Authored now: gear 6e7, wing 2.5e7. The gear's own overload model went
  from 1.5 to 2.5 times the design drop's peak, and scales up for a craft heavier than its design.
- **Aero mesh.** KSA's aero mesh used the wing's stand-in collider box. `WingAeroHook.cs` swaps it, as
  shapes are gathered (`AeroMeshSource.Gather`, `AeroShapeSetBuilder.TryAdd`), for a convex hull of
  the wing's own mesh (`AeroShapeKind.Hull`, built with Bepu's `ConvexHullHelper.CreateShape` in the
  mod's own pool, kept per shape). No error in the game; not yet seen in the aero overlay. A hull
  fills the hollow side of a cambered wing. The contact collider is still the stand-in.
