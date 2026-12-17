# Cruelty Squad mount for s&box

An [s&box](https://sbox.game) game mount for [Cruelty Squad](https://store.steampowered.com/app/1388770/Cruelty_Squad/)
(Godot 3.5.2, Steam app 1388770). It reads the game's `crueltysquad.pck` from your own install at runtime and
turns its levels, props, characters, weapons and sounds into s&box content.

**Nothing from the game is included in this repository.** You need to own and install Cruelty Squad.

It's laid out like a project in Facepunch's [`sbox-mounts`](https://github.com/Facepunch/sbox-mounts) repo.

## What works

- **Levels:** every level and bonus level as a playable s&box scene, with brush geometry and collision,
  props, pickups, doors, switches, elevators, breakables, water, the sky, fog (including Godot's height fog),
  the game's day/night cycle and lighting baked on load.
- **Look:** the game's PSX-style shading (vertex snapping, affine textures), its texture filtering and mipmaps,
  animated textures, billboards and strobe lights.
- **Weapons:** the game's guns as s&box weapons, with view models, sway, the mouse-drag reload, zoom,
  reticle and laser dot, including special weapons like the flamethrower, tranquilliser pistol, Cerebral Bore
  and baton.
- **Enemies:** the game's NPCs with their hitboxes, headshots, armour, gibs, burning, poison and more.
- **Vehicles**, **gore**, **explosions**, **gas** and other effects.
- **Sounds and music:** all of the game's sounds, and each level's music on s&box's Music mixer.

## Using it

1. Install Cruelty Squad from Steam.
2. Copy the `Godot` folder into a clone of [`Facepunch/sbox-mounts`](https://github.com/Facepunch/sbox-mounts) and build it
   with that repo's `BuildMounts.bat`, or open `Godot/.sbproj` in the s&box editor.
3. Compile the shaders in `Godot/Assets/shaders/crueltysquad` in the editor (compiled shaders aren't committed).

With the game installed, its content shows up in s&box under the Cruelty Squad mount.

## Layout

- `Godot/Code/Godot/`: reading Godot 3 data with no s&box dependency (PCK archives, import and remap
  files, binary and text resources, textures, audio, meshes, scenes, level assembly and light baking).
- `Godot/Code/Resource/`: the s&box resource loaders (levels, props, textures, sounds, weapons, NPCs, vehicles).
- `Godot/Code/Gameplay/`: components that reproduce the game's behaviour in s&box.
- `Godot/Assets/shaders/crueltysquad/`: the mount's shaders.
- `Tests/Harness`: runs the format code over a real `crueltysquad.pck`
  (`dotnet run --project Tests/Harness -- "<path to crueltysquad.pck>" Tests/out`).
- `Tests/SboxStubs`: a compile check against a minimal stub of the s&box API.
- `Tests/RealCompile`: builds the installable mount DLL against your real s&box assemblies, without the editor:
  ```
  cd Tests/RealCompile
  python gen_subscribers.py ../../Godot/Code UpdateSubscribers.cs
  dotnet build -c Release -p:AssemblyName=package.local.crueltysquad -p:SboxManaged="C:/Program Files (x86)/Steam/steamapps/common/sbox/bin/managed"
  ```
  then copy `bin/Release/net10.0/package.local.crueltysquad.dll` to `<s&box>/mounts/Godot/`. Run
  `gen_subscribers.py` after adding a component with `OnUpdate`/`OnFixedUpdate`, or it won't tick.

## Legal

Cruelty Squad is © Consumer Softproducts. This project isn't affiliated with or endorsed by Consumer
Softproducts or Facepunch. The mount's own code is under the MIT license; see `LICENSE`.
