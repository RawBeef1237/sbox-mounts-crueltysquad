using System;
using CrueltySquad.Godot;
using Sandbox.Rendering;

namespace CrueltySquad;

/// <summary>
/// Builds a Cruelty Squad level as an s&box scene: brush geometry with collision, placed props and pickups,
/// the player start, lights, ambient light, fog and the panorama sky.
/// </summary>
sealed class GodotLevelLoader : SceneLoader<CrueltySquadMount>
{
	public string ScenePath { get; }

	/// <param name="developerOnly">Hide the scene from normal map lists (the game's empty test levels).</param>
	public GodotLevelLoader( string scenePath, bool developerOnly )
	{
		ScenePath = scenePath;
		Flags = Flags.WithFlag( ResourceFlags.DeveloperOnly, developerOnly );
	}

	public override string Title => Host?.GetLevelTitle( ScenePath );

	protected override Texture GetThumbnail() => Host?.GetTexture( System.IO.Path.ChangeExtension( ScenePath, ".png" ) );

	/// <summary>Split-up fixed props (the trees and their billboard leaves), shared between instances for this build only.</summary>
	readonly Dictionary<string, FixedProp> _fixedProps = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The level as assembled (kept with its baked lighting), to build its models again if a reload asks for them.</summary>
	LevelDescription Level() => Lightmaps().Level;

	/// <summary>The level with its baked lighting (assembled and baked once, then kept).</summary>
	LevelLightmaps Lightmaps() => LevelLightmaps.Get( ScenePath, () => LevelAssembler.Assemble( Host.GodotFiles, ScenePath ) );

	protected override void BuildScene()
	{
		_fixedProps.Clear();
		var lightmaps = Lightmaps();
		var level = lightmaps.Level;

		foreach ( var warning in level.Warnings.Distinct().Take( 20 ) )
			Log.Warning( $"Cruelty Squad: {ScenePath}: {warning}" );

		var world = new GameObject( true, "world" );
		BuildBrushes( level, world );
		BuildEnvironment( level, world );
		if ( lightmaps.Baked )
		{
			lightmaps.AddProbeVolume( world ); // the level's lamps and sun are in the lightmaps and probes
			BuildStrobes( level, world );
		}
		else
		{
			BuildLights( level, world );
		}
		var sounds = BuildSounds( level, world );
		var music = BuildMusic( world );
		var props = BuildInstances( level );

		var doors = level.Brushes.Count( b => DoorKind( b.ClassName ) is not null && b.Geometry.Parts.Count > 0 );
		var translucent = level.Brushes.SelectMany( b => b.Geometry.Parts ).Count( p => p.Material.IsTranslucent );
		Log.Info( $"Cruelty Squad: built {ScenePath}: {level.Brushes.Count} brushes ({doors} doors), {props} props, {sounds}/{level.Sounds.Count} sounds, music {music ?? "none"}, {translucent} translucent surfaces" );
	}

	void BuildBrushes( LevelDescription level, GameObject world )
	{
		// Each brush gets the surface of what most of it is made of (glass, metal, wood...).
		Surface SurfaceOf( LevelBrush brush ) => Host.SurfaceFor( MaterialSurfaces.Dominant( brush.Geometry.Parts ) );
		var doors = new List<(BBox Bounds, Sandbox.Mapping.Door Door)>();

		foreach ( var brush in level.Brushes )
		{
			if ( DoorKind( brush.ClassName ) is { } kind && brush.Geometry.Parts.Count > 0 )
			{
				if ( BuildDoor( brush, kind, world, SurfaceOf( brush ) ) is { } built )
					doors.Add( built );
				continue;
			}

			if ( brush.ClassName == "Env_Rotation_Y" && brush.Geometry.Parts.Count > 0 )
			{
				BuildRotator( brush, world, SurfaceOf( brush ) );
				continue;
			}

			if ( brush.ClassName == "Elevator" && brush.Geometry.Parts.Count > 0 )
			{
				BuildElevator( level, brush, world, SurfaceOf( brush ) );
				continue;
			}

			if ( brush.ClassName == "Elevator_Stopper" )
				continue;

			var model = BrushModel( brush, ModelName( brush ) );
			if ( model is null )
				continue;

			var go = new GameObject( false, brush.Name ) { Parent = world };

			if ( brush.Geometry.Parts.Count > 0 )
				go.AddComponent<ModelRenderer>().Model = model;

			if ( brush.Geometry.Colliders.Count > 0 )
			{
				var collider = go.AddComponent<ModelCollider>();
				collider.Model = model;
				collider.Static = true;
				collider.Surface = SurfaceOf( brush );
			}

			if ( brush.ClassName is "Destructible" or "Destructible_Static" or "Destructible_Armored" )
			{
				var breakable = go.AddComponent<CrueltySquadBreakable>();
				breakable.Armored = brush.ClassName == "Destructible_Armored";
				breakable.BreakSound = Host.GetSoundEvent( "Sfx/Environment/doorkick.wav" );
				breakable.DebrisMaterial = brush.Geometry.Parts.Count > 0 ? Host.GetMaterial( brush.Geometry.Parts[0].Material ) : null;
			}

			go.Enabled = true;
		}

		foreach ( var brush in level.Brushes )
		{
			if ( brush.ClassName == "Ladder" )
				BuildLadder( brush, world );
			else if ( brush.ClassName is "Water" or "Water_Toxic" )
				BuildWater( brush, world );
		}

		foreach ( var brush in level.Brushes )
		{
			if ( brush.ClassName == "Switch" )
				BuildSwitch( brush, world, doors );
		}
	}

	/// <summary>
	/// A water volume (Water.gd, Toxic_Water.gd) becomes a trigger tagged "water": the player controller's swim mode
	/// takes over in any water-tagged trigger deep enough. The water surface itself is drawn by the brush's mesh.
	/// </summary>
	/// <summary>
	/// An elevator (Elevator.gd): built around its centre with a moving collider, and stopped by every Elevator_Stopper
	/// volume in the level.
	/// </summary>
	void BuildElevator( LevelDescription level, LevelBrush brush, GameObject world, Surface surface )
	{
		var points = brush.Geometry.Parts.SelectMany( p => p.Positions ).Select( PropModels.ToSbox ).ToList();
		if ( points.Count == 0 )
			return;
		var center = BBox.FromPoints( points ).Center;

		var model = BrushModel( brush, ModelName( brush ) );
		if ( model is null )
			return;

		// What touches the stoppers is its collision shape (the mesh where it has none).
		var hull = brush.Geometry.Colliders
			.SelectMany( c => c.Kind is PropColliderKind.Hull or PropColliderKind.Mesh ? c.Points.Select( PropModels.ToSbox ) : [] )
			.ToList();
		var bounds = BBox.FromPoints( hull.Count > 0 ? hull : points );

		var go = new GameObject( false, brush.Name ) { Parent = world, WorldPosition = center };
		go.AddComponent<ModelRenderer>().Model = model;

		if ( brush.Geometry.Colliders.Count > 0 )
		{
			var collider = go.AddComponent<ModelCollider>();
			collider.Model = model;
			collider.Static = false;
			collider.Surface = surface;
		}

		var elevator = go.AddComponent<CrueltySquadElevator>();
		elevator.LocalBounds = bounds.Translate( -center );
		elevator.SoundOffset = PropModels.ToSbox( brush.Origin ) - center;
		elevator.Stoppers = level.Brushes
			.Where( b => b.ClassName == "Elevator_Stopper" )
			.Select( b => AreaBounds( b.AreaShapes ) )
			.Where( b => b.HasValue )
			// Godot's 4 cm collision margin: an elevator resting flush on its stopper is touching it.
			.Select( b => b.Value.Grow( 0.04f * SboxSpace.InchesPerMetre ) )
			.ToList();
		// unit_size 10; the bell at +3 dB, the move loop at +2.
		var unit = 10 * SboxSpace.InchesPerMetre;
		elevator.BellSound = Host.GetSoundEvent( "Sfx/Environment/Elevator_Bell.wav", MathF.Pow( 10, 3 / 20f ), 1, unit * 10, unit );
		elevator.MoveSound = Host.GetSoundEvent( "Sfx/Environment/Elevator_Move.wav", MathF.Pow( 10, 2 / 20f ), 1, unit * 10, unit );

		go.Enabled = true;
	}

	/// <summary>
	/// A spinning brush (Env_Rotation_Y): built around the entity's origin, which it turns about, with a moving collider.
	/// </summary>
	void BuildRotator( LevelBrush brush, GameObject world, Surface surface )
	{
		var origin = PropModels.ToSbox( brush.Origin );
		var model = BrushModel( brush, ModelName( brush ) );
		if ( model is null )
			return;

		var go = new GameObject( false, brush.Name ) { Parent = world, WorldPosition = origin };
		go.AddComponent<ModelRenderer>().Model = model;

		if ( brush.Geometry.Colliders.Count > 0 )
		{
			var collider = go.AddComponent<ModelCollider>();
			collider.Model = model;
			collider.Static = false;
			collider.Surface = surface;
		}

		// rotation_speed is radians a second (default 1); the game takes it off rotation.y.
		var speed = brush.Properties.TryGetValue( "rotation_speed", out var value ) && float.TryParse( value?.ToString(),
			System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var s ) ? s : 1f;
		go.AddComponent<CrueltySquadRotator>().Speed = -speed * 180f / MathF.PI;

		go.Enabled = true;
	}

	const string RandomFood = "Entities/Physics_Objects/random_food.tscn";
	const string Speaker = "Entities/Props/Speaker.tscn";
	const string CopLight = "Entities/Props/coplight.tscn";

	static readonly string[] FoodVariants =
	[
		"Entities/Physics_Objects/chips1.tscn",
		"Entities/Physics_Objects/can1.tscn",
		"Entities/Physics_Objects/pizzaslice.tscn",
	];

	void BuildWater( LevelBrush brush, GameObject world )
	{
		var n = 0;
		foreach ( var c in brush.AreaShapes.Colliders )
		{
			if ( c.Points is not { Length: > 0 } )
				continue;

			var bounds = BBox.FromPoints( c.Points.Select( PropModels.ToSbox ) );
			var go = new GameObject( false, $"{brush.Name}_water{n++}" ) { Parent = world, WorldPosition = bounds.Center };
			go.Tags.Add( "water" );

			var box = go.AddComponent<BoxCollider>();
			box.Scale = bounds.Size;
			box.Static = true;
			box.IsTrigger = true;

			// No splash going in or out, as in the game (the sandbox game's WaterVolume would add one).
			go.AddComponent<CrueltySquadQuietWater>();

			go.Enabled = true;
		}
	}

	/// <summary>
	/// A ladder's Area volume becomes a trigger tagged "ladder": the player controller's ladder mode climbs any trigger
	/// with that tag it touches, facing it from its thin side.
	/// </summary>
	void BuildLadder( LevelBrush brush, GameObject world )
	{
		var n = 0;
		foreach ( var c in brush.AreaShapes.Colliders )
		{
			if ( c.Points is not { Length: > 0 } )
				continue;

			var bounds = BBox.FromPoints( c.Points.Select( PropModels.ToSbox ) );
			var go = new GameObject( false, $"{brush.Name}_ladder{n++}" ) { Parent = world, WorldPosition = bounds.Center };
			go.Tags.Add( "ladder" );

			var box = go.AddComponent<BoxCollider>();
			box.Scale = bounds.Size;
			box.Static = true;
			box.IsTrigger = true;

			go.Enabled = true;
		}
	}

	/// <summary>
	/// A switch is an invisible trigger volume; the player's use trace hits triggers, so pressing anywhere in it works.
	/// Like the game's Area, it acts on every door its volume overlaps.
	/// </summary>
	/// <summary>The world bounds of an Area entity's collision shapes (a switch's or a stopper's volume), or null.</summary>
	static BBox? AreaBounds( PropGeometry shapes )
	{
		var points = new List<Vector3>();
		foreach ( var c in shapes.Colliders )
		{
			switch ( c.Kind )
			{
				case PropColliderKind.Hull:
				case PropColliderKind.Mesh:
					points.AddRange( c.Points.Select( PropModels.ToSbox ) );
					break;
				default:
					var r = c.Radius * SboxSpace.InchesPerMetre;
					foreach ( var end in new[] { c.Center, c.Kind == PropColliderKind.Capsule ? c.End : c.Center } )
					{
						points.Add( PropModels.ToSbox( end ) - r );
						points.Add( PropModels.ToSbox( end ) + r );
					}
					break;
			}
		}

		if ( points.Count == 0 )
			return null;

		return BBox.FromPoints( points );
	}

	void BuildSwitch( LevelBrush brush, GameObject world, List<(BBox Bounds, Sandbox.Mapping.Door Door)> doors )
	{
		if ( AreaBounds( brush.AreaShapes ) is not { } bounds )
			return;

		var reach = bounds.Grow( 1 );
		var targets = doors.Where( d => d.Bounds.Overlaps( reach ) ).Select( d => d.Door ).ToList();

		// Switches that work things the mount doesn't build yet would only show a prompt that does nothing.
		if ( targets.Count == 0 )
			return;

		var go = new GameObject( false, brush.Name ) { Parent = world, WorldPosition = bounds.Center };
		var box = go.AddComponent<BoxCollider>();
		box.Scale = bounds.Size;
		box.IsTrigger = true;

		var component = go.AddComponent<CrueltySquadSwitch>();
		component.Doors = targets;
		component.PressSound = Host.GetSoundEvent( "Sfx/Environment/Elevator_Bell.wav" );
		component.ErrorSound = Host.GetSoundEvent( "Sfx/UI/UI_selection.wav" );

		go.Enabled = true;
	}

	/// <summary>
	/// Built models get a name with a model extension: when the engine rebuilds the scene from its saved form
	/// (play mode, loading a map in a running game) it finds them again by that name.
	/// </summary>
	/// <summary>
	/// A brush's model name: under this level's own path, so when s&box loads a cached copy of the level it asks this
	/// loader for the model again (ResolveChild) instead of looking for a file that was never there.
	/// </summary>
	string ModelName( LevelBrush brush ) => $"{Path}/brush/{brush.Name}.vmdl";

	/// <summary>
	/// A brush's model as the level builds it: doors around their centre, spinning brushes around their origin and
	/// movable, everything else fixed where it is.
	/// </summary>
	Model BrushModel( LevelBrush brush, string name )
	{
		if ( brush.ClassName == "Env_Rotation_Y" )
			return PropModels.Build( Host, name, brush.Geometry, movable: true, PropModels.ToSbox( brush.Origin ) );

		if ( DoorKind( brush.ClassName ) is not null || brush.ClassName == "Elevator" )
		{
			var points = brush.Geometry.Parts.SelectMany( p => p.Positions ).Select( PropModels.ToSbox ).ToList();
			if ( points.Count == 0 )
				return null;
			return PropModels.Build( Host, name, brush.Geometry, movable: false, BBox.FromPoints( points ).Center );
		}

		// Static brushes carry the level's baked light.
		var lightmaps = Lightmaps();
		if ( lightmaps.Baked )
			return PropModels.Build( Host, name, brush.Geometry, movable: false, Vector3.Zero, Host.GetMaterial,
				( part, hull ) => lightmaps.Meshes( Host, part, hull, Vector3.Zero ) );
		return PropModels.Build( Host, name, brush.Geometry, movable: false );
	}

	/// <summary>
	/// A model of this level asked for by name (a reload of the level, from s&box's cached copy): brushes are
	/// <c>brush/{name}.vmdl</c>, spinning props <c>spinner/{node path}.vmdl</c>, the fixed props' solid parts <c>fixed/{scene}.vmdl</c> and their leaves
	/// <c>billboardN/{scene}.vmdl</c>, all built again from the game files.
	/// </summary>
	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = default;
		if ( name is null || !name.EndsWith( ".vmdl", StringComparison.OrdinalIgnoreCase ) )
			return null;

		type = ResourceType.Model;
		return new LevelModelLoader( name.TrimStart( '/' )[..^5] );
	}

	/// <summary>Builds one of this level's models again; see <see cref="ResolveChild"/>.</summary>
	internal Model RebuildModel( string key, string name )
	{
		try
		{
			var slash = key.IndexOf( '/' );
			if ( slash <= 0 )
				return null;
			var kind = key[..slash].ToLowerInvariant();
			var rest = key[(slash + 1)..];

			if ( kind == "brush" )
			{
				// The engine asks in lower case (entity_67_door for entity_67_Door).
				var brush = Level().Brushes.FirstOrDefault( b => string.Equals( b.Name, rest, StringComparison.OrdinalIgnoreCase ) );
				return brush is null ? null : BrushModel( brush, name );
			}

			if ( kind == "spinner" )
			{
				var spinner = Level().Instances.FirstOrDefault( i => string.Equals( i.NodePath, rest, StringComparison.OrdinalIgnoreCase ) );
				return spinner is null ? null : SpinnerModel( spinner, name );
			}

			// A fixed prop's pieces, named with this level's path in front.
			var prop = Host.GetFixedProp( rest, new Dictionary<string, FixedProp>( StringComparer.OrdinalIgnoreCase ), Path );
			if ( prop is null )
				return null;
			if ( kind == "fixed" )
				return prop.Model;
			if ( kind.StartsWith( "billboard", StringComparison.Ordinal ) && int.TryParse( kind[9..], out var index )
				&& index >= 0 && index < prop.Billboards.Count )
				return prop.Billboards[index].Model;
		}
		catch ( Exception e )
		{
			Log.Warning( $"Cruelty Squad: {ScenePath}: rebuilding {key}: {e.Message}" );
		}
		return null;
	}

	/// <summary>Which Qodot entity classes are doors the player can use. The game's locked special doors stay shut.</summary>
	static CrueltySquadDoorKind? DoorKind( string className ) => className switch
	{
		"Door" => CrueltySquadDoorKind.Swing,
		"Elevator_Door" => CrueltySquadDoorKind.Slide,
		"Elevator_Door_Down" => CrueltySquadDoorKind.SlideDown,
		"Elevator_Door_Switch_Exclusive" => CrueltySquadDoorKind.SwitchOnly,
		_ => null,
	};

	(BBox, Sandbox.Mapping.Door)? BuildDoor( LevelBrush brush, CrueltySquadDoorKind kind, GameObject world, Surface surface )
	{
		var points = brush.Geometry.Parts.SelectMany( p => p.Positions ).Select( PropModels.ToSbox ).ToList();
		var bounds = BBox.FromPoints( points );
		var center = bounds.Center;

		var model = BrushModel( brush, ModelName( brush ) );
		if ( model is null )
			return null;

		// The game picks the door's long horizontal axis. Godot +x is s&box -y and Godot +z is s&box -x, so the
		// game's hinge at the Godot minimum of that axis is the s&box maximum.
		var alongY = bounds.Size.y >= bounds.Size.x;

		var go = new GameObject( false, brush.Name ) { Parent = world, WorldPosition = center };
		go.AddComponent<ModelRenderer>().Model = model;

		// Off the navmesh (CrueltySquadNavDoors): NPCs path through the doorway, shut or open.
		go.Tags.Add( CrueltySquadNavDoors.Tag );
		world.GetOrAddComponent<CrueltySquadNavDoors>();

		var collider = go.AddComponent<ModelCollider>();
		collider.Model = model;
		collider.Surface = surface;

		var door = go.AddComponent<Sandbox.Mapping.Door>();
		door.IsUsable = true;
		door.OpenTooltipTitle = "Open";
		door.CloseTooltipTitle = "Close";

		if ( kind == CrueltySquadDoorKind.Swing )
		{
			var hinge = alongY
				? new Vector3( center.x, bounds.Maxs.y, center.z )
				: new Vector3( bounds.Maxs.x, center.y, center.z );

			// A fixed sibling, so the hinge stays put while the door turns around it.
			var pivot = new GameObject( true, $"{brush.Name}_hinge" ) { Parent = world, WorldPosition = hinge };

			door.Mode = Sandbox.Mapping.Door.DoorMode.Rotating;
			door.Pivot = pivot;
			door.TargetAngle = 90;
			door.OpenAwayFromPlayer = true;
			door.Speed = 115; // the game turns doors at 2 rad/s
			door.AutoClose = false;

			// Door.gd: 100 health. Shot through, or kicked in by an angry enemy, it bursts with doorkick.wav (at 0.6
			// pitch, +4 dB) into pieces of itself.
			var breakable = go.AddComponent<CrueltySquadBreakable>();
			breakable.BreakSound = Host.GetSoundEvent( "Sfx/Environment/doorkick.wav", MathF.Pow( 10, 4 / 20f ), 0.6f, 10 * 39.3701f * 10, 10 * 39.3701f );
			breakable.DebrisMaterial = Host.GetMaterial( brush.Geometry.Parts[0].Material );
		}
		else if ( kind is CrueltySquadDoorKind.SlideDown or CrueltySquadDoorKind.SwitchOnly )
		{
			// down_door.gd / down_switch_door.gd: sink by the door's height at 2 m/s. The usable kind closes again
			// after 5 seconds; the switch-only kind can't be used directly and stays open.
			var switchOnly = kind == CrueltySquadDoorKind.SwitchOnly;
			door.Mode = Sandbox.Mapping.Door.DoorMode.Sliding;
			door.SlideOffset = new Vector3( 0, 0, -bounds.Size.z );
			door.Speed = 2 * 39.3701f;
			door.IsUsable = !switchOnly;
			door.AutoClose = !switchOnly;
			door.AutoCloseDelay = switchOnly ? -1 : 5;

			// door_concrete.wav repeats for as long as the door moves.
			var loop = go.AddComponent<CrueltySquadDoorSound>();
			loop.Door = door;
			loop.Sound = Host.GetSoundEvent( "Sfx/Environment/door_concrete.wav" );
		}
		else
		{
			// The game slides elevator doors toward the Godot minimum of the long axis (s&box +y or +x)
			// at 2 m/s, and closes them after 5 seconds.
			door.Mode = Sandbox.Mapping.Door.DoorMode.Sliding;
			door.SlideOffset = alongY ? new Vector3( 0, bounds.Size.y, 0 ) : new Vector3( bounds.Size.x, 0, 0 );
			door.Speed = 2 * 39.3701f;
			door.AutoClose = true;
			door.AutoCloseDelay = 5;

			// door_concrete.wav repeats for as long as the door moves.
			var loop = go.AddComponent<CrueltySquadDoorSound>();
			loop.Door = door;
			loop.Sound = Host.GetSoundEvent( "Sfx/Environment/door_concrete.wav" );
		}

		go.Enabled = true;
		return (bounds, door);
	}

	int BuildSounds( LevelDescription level, GameObject world )
	{
		if ( level.Sounds.Count == 0 )
			return 0;

		var placed = 0;

		var parent = new GameObject( true, "sounds" ) { Parent = world };

		foreach ( var sound in level.Sounds )
		{
			// Godot fades a 3D sound over unit_size and cuts it at max_distance (0 = never).
			var distance = sound.Positional
				? (sound.MaxDistance > 0 ? sound.MaxDistance : MathF.Max( 10, sound.UnitSize * 40 )) * SboxSpace.InchesPerMetre
				: 0;

			// Godot's inverse-distance model: full volume within unit_size, then falling as unit_size / distance.
			var soundEvent = Host.GetSoundEvent( sound.Stream, MathF.Pow( 10, sound.VolumeDb / 20 ), sound.Pitch, distance,
				sound.Positional ? sound.UnitSize * SboxSpace.InchesPerMetre : 0 );
			if ( soundEvent is null )
				continue;

			var go = new GameObject( true, sound.Name ?? "sound" ) { Parent = parent };
			go.WorldPosition = PropModels.ToSbox( sound.Transform.Origin );

			var point = go.AddComponent<SoundPointComponent>();
			point.SoundEvent = soundEvent;
			point.PlayOnStart = true;
			point.Force2d = !sound.Positional;
			placed++;
		}

		return placed;
	}

	/// <summary>The level's music, on the level's music object and the Music mixer (CrueltySquadMusic). Returns the track, or null.</summary>
	string BuildMusic( GameObject world )
	{
		var track = LevelMusic.For( ScenePath );
		if ( track is null || Host.Catalog.Find( track ) is not { Kind: GodotAssetKind.Sound } )
			return null;

		// As the Quake mount's campaign object: networked, so the host's track reaches everyone.
		var go = new GameObject( world, true, "music" ) { NetworkMode = NetworkMode.Object };
		go.AddComponent<CrueltySquadMusic>().Track = $"mount://{Host.Ident}/{track}.vsnd";
		return track;
	}

	/// <summary>The real-time green flashes of the level's strobe lights (Levels/strobe.gd); see <see cref="CrueltySquadStrobe"/>.</summary>
	void BuildStrobes( LevelDescription level, GameObject world )
	{
		foreach ( var light in level.Lights.Where( l => l.Script == LevelLightBaker.StrobeScript ) )
		{
			var go = new GameObject( true, light.Name ?? "strobe" ) { Parent = world, WorldPosition = PropModels.ToSbox( light.Transform.Origin ) };
			var point = go.AddComponent<PointLight>();
			point.Radius = light.Range * SboxSpace.InchesPerMetre;
			point.Shadows = false;
			go.AddComponent<CrueltySquadStrobe>().Light = point;
		}
	}

	static float Linear( float c ) => c <= 0.04045f ? c / 12.92f : MathF.Pow( (c + 0.055f) / 1.055f, 2.4f );

	void BuildEnvironment( LevelDescription level, GameObject world )
	{
		var env = level.Environment;
		if ( env is null )
			return;

		// Night_Cycle.gd on the level's sun follows the computer's clock: the fog (and a plain background) darkens
		// towards midnight, and so does the sky unless the level is permanight (which keeps its own brightness).
		var sun = level.Lights.FirstOrDefault( l => l.Script == LevelLightBaker.NightCycleScript );
		var night = sun is not null ? LevelLightBaker.NightCycleLight( LevelLightmaps.Hour ) : 1f;
		var fogColor = new GdColor( env.FogColor.R * night, env.FogColor.G * night, env.FogColor.B * night, 1 );
		var skyEnergy = env.SkyEnergy;
		if ( sun is not null && sun.Properties.GetValueOrDefault( "permanight" ) is not true )
		{
			var minLight = sun.Properties.GetValueOrDefault( "min_light" ) switch { float f => f, int i => i, _ => 0f };
			skyEnergy = Math.Clamp( night, minLight, 1 );
		}

		var ambient = env.AmbientColor;
		var ambientColor = new Color( ambient.R, ambient.G, ambient.B ) * env.AmbientEnergy;
		var ambientLight = world.AddComponent<AmbientLight>();
		ambientLight.Color = ambientColor;

		// Animated textures (the TV static) flip through their frames while the level runs; the animator also tells the
		// PSX characters what ambient to leave out (the baked probes carry it in linear colour, the ambient light as given).
		var animator = world.AddComponent<CrueltySquadLevelAnimator>();
		animator.Ambient = Lightmaps().Baked
			? new Vector3( Linear( ambient.R ), Linear( ambient.G ), Linear( ambient.B ) ) * env.AmbientEnergy
			: new Vector3( ambientColor.r, ambientColor.g, ambientColor.b );
		animator.ScreenSpaceReflections = env.ScreenSpaceReflections;

		Fog fog = null;
		if ( env.FogEnabled )
		{
			fog = world.AddComponent<Fog>();
			fog.FogEnabled = true;
			fog.Mode = FogMode.Distance;
			fog.DistanceMetric = FogDistanceMetric.ViewDepth;
			fog.DistanceRange = new( env.FogBegin * SboxSpace.InchesPerMetre, MathF.Max( env.FogBegin + 0.01f, env.FogEnd ) * SboxSpace.InchesPerMetre );
			fog.MaximumOpacity = 1;
			fog.FalloffExponent = 1;
			fog.ColorSource = FogColorSource.Constant;
			fog.Color = new Color( fogColor.R, fogColor.G, fogColor.B );
			fog.SunLightingEnabled = false;
			fog.SkyAffect = 0; // Godot's depth fog leaves the sky clear

			// Godot's height fog goes by a surface's height alone, as s&box's does; its smoothstep curve is matched by s&box's
			// power curve over a fitted range.
			if ( env.FogHeightEnabled && MathF.Abs( env.FogHeightMax - env.FogHeightMin ) > 0.01f )
			{
				var (offset, length, exponent) = FitHeightFog( env.FogHeightMin, env.FogHeightMax, env.FogHeightCurve );
				fog.HeightEnabled = true;
				fog.HeightOffset = offset * SboxSpace.InchesPerMetre;
				fog.HeightGradientLength = length * SboxSpace.InchesPerMetre;
				fog.HeightExponent = exponent;
				fog.HeightColorSource = FogColorSource.Constant;
				fog.HeightColor = new Color( fogColor.R, fogColor.G, fogColor.B, 1 );
			}
		}

		// Night_Cycle's darkness (Paradise): under the street the sun, the ambient light and the fog go black and the music
		// fades away.
		if ( sun is not null && sun.Properties.GetValueOrDefault( "darkness" ) is true )
		{
			var dark = world.AddComponent<CrueltySquadDarkness>();
			dark.Fog = fog;
			dark.FogColor = new Color( env.FogColor.R, env.FogColor.G, env.FogColor.B );
			dark.Ambient = ambientLight;
			dark.AmbientColor = ambientColor;
			if ( Lightmaps().Baked )
			{
				LevelLightBaker.Daylight( level, LevelLightmaps.Hour, out var bakedAmbient, out var bakedSun, out var toSun );
				dark.Baked = true;
				dark.BakedAmbient = new Vector3( bakedAmbient.X, bakedAmbient.Y, bakedAmbient.Z );
				dark.BakedSun = new Vector3( bakedSun.X, bakedSun.Y, bakedSun.Z );
				dark.SunDirection = new Vector3( toSun.X, toSun.Y, toSun.Z );
			}
		}

		var sky = env.BackgroundMode is 2 or 3 && env.SkyPanorama is not null
			? Host.GetSkyMaterial( env.SkyPanorama, env.SkyOrientation )
			: Host.GetSolidSkyMaterial( sun is not null ? fogColor : env.BackgroundColor );

		if ( sky is not null )
		{
			var go = new GameObject( true, "sky" ) { Parent = world };
			var skybox = go.AddComponent<SkyBox2D>();
			skybox.SkyMaterial = sky;
			// Godot reflects the panorama sky in shiny surfaces (the marble floors, mirrored windows) whatever the ambient.
			skybox.SkyIndirectLighting = true;
			skybox.Tint = Color.White * skyEnergy;

			// Every level's WorldEnvironment runs the game's sky_rotator script, which slowly spins the sky.
			var rotator = go.AddComponent<CrueltySquadSkyRotator>();
			rotator.Speed = env.SkyRotationSpeed * 180f / MathF.PI;
			rotator.AroundHorizontalAxis = env.SkyRotatesAroundX;
		}
	}

	/// <summary>
	/// s&box's height fog for Godot's: Godot's is pow(smoothstep(min, max, y), curve); s&box's pow(clamp(1 - (z - offset) /
	/// length), exponent) (a negative length turns it upwards). Fits offset, length and exponent (metres) over the
	/// range the fog thickens through.
	/// </summary>
	internal static (float Offset, float Length, float Exponent) FitHeightFog( float min, float max, float curve )
	{
		var span = MathF.Abs( max - min );
		var down = min > max;
		curve = MathF.Max( curve, 0.001f );

		// Along u, metres into the fog from min: Godot's amount, and s&box's (start + u) / length.
		const int Samples = 32;
		var us = new float[Samples];
		var target = new float[Samples];
		for ( var i = 0; i < Samples; i++ )
		{
			var u = span * (-0.04f + 0.84f * i / (Samples - 1));
			var t = Math.Clamp( u / span, 0, 1 );
			us[i] = u;
			target[i] = MathF.Pow( t * t * (3 - 2 * t), curve );
		}

		(float Error, float Start, float Length, float Exponent) best = (float.MaxValue, 0, span, 1);
		for ( var a = -0.05f; a <= 0.0501f; a += 0.005f )
			for ( var l = 0.3f; l <= 1.5f; l += 0.02f )
				for ( var e = 0.1f; e <= 3f; e += 0.02f )
				{
					var error = 0f;
					for ( var i = 0; i < Samples && error < best.Error; i++ )
					{
						var g = Math.Clamp( (a * span + us[i]) / (l * span), 0, 1 );
						error = MathF.Max( error, MathF.Abs( MathF.Pow( g, e ) - target[i] ) );
					}
					if ( error < best.Error )
						best = (error, a * span, l * span, e);
				}

		// s&box's gradient is 1 at offset and 0 a length beyond it.
		return down
			? (min + best.Start - best.Length, best.Length, best.Exponent)
			: (min + best.Length - best.Start, -best.Length, best.Exponent);
	}

	void BuildLights( LevelDescription level, GameObject world )
	{
		var parent = new GameObject( true, "lights" ) { Parent = world };

		foreach ( var light in level.Lights )
		{
			var go = new GameObject( true, light.Name ?? "light" ) { Parent = parent };
			var color = new Color( light.Color.R, light.Color.G, light.Color.B ) * light.Energy;
			var transform = PropModels.ToSbox( light.Transform );
			go.WorldPosition = transform.Position;

			var direction = PropModels.ToSboxDirection( light.Direction );
			if ( direction.Length > 1e-6f )
				go.WorldRotation = Rotation.LookAt( direction.Normal );

			switch ( light.Kind )
			{
				case LevelLightKind.Directional:
				{
					var sun = go.AddComponent<DirectionalLight>();
					sun.LightColor = color;
					sun.Shadows = false;
					break;
				}

				case LevelLightKind.Spot:
				{
					var spot = go.AddComponent<SpotLight>();
					spot.LightColor = color;
					spot.Radius = light.Range * SboxSpace.InchesPerMetre;
					spot.ConeOuter = light.SpotAngle;
					spot.ConeInner = light.SpotAngle * 0.8f;
					spot.Shadows = light.Shadows;
					break;
				}

				default:
				{
					var point = go.AddComponent<PointLight>();
					point.LightColor = color;
					point.Radius = light.Range * SboxSpace.InchesPerMetre;
					point.Shadows = light.Shadows;
					break;
				}
			}
		}
	}

	/// <summary>
	/// coplight.tscn (Apartment Atrocity): a blue and a red spotlight back to back, spun by Rotator_Y_Spatial.gd at
	/// rotation_speed 3 rad/s from a random start, with the looping police siren (Sfx/alarm.ogg, pitch 0.67,
	/// unit_size 9.4) playing from it.
	/// </summary>
	void BuildCopLight( LevelInstance instance, Transform transform, GameObject parent )
	{
		var go = new GameObject( false, instance.Name ?? "coplight" ) { Parent = parent, WorldTransform = transform.WithScale( 1 ) };
		go.AddComponent<CrueltySquadRotator>().Speed = -3 * 180f / MathF.PI;

		// SpotLights shine down their node's -Z; the red one is turned half way round.
		var forward = PropModels.ToSboxDirection( new GdVector3( 0, 0, -1 ) ).Normal;
		foreach ( var (name, color, direction) in new[] { ("bluelight", new Color( 0, 0.0392157f, 1 ), forward), ("redlight", new Color( 1, 0, 0 ), -forward) } )
		{
			var lamp = new GameObject( go, true, name );
			lamp.LocalRotation = Rotation.LookAt( direction );
			var spot = lamp.AddComponent<SpotLight>();
			spot.LightColor = color * 13.45f;
			spot.Radius = 39.1f * SboxSpace.InchesPerMetre;
			spot.ConeOuter = 45;
			spot.ConeInner = 36;
			spot.Shadows = false;
		}

		// As BuildSounds hears a level's 3D sounds: full volume within unit_size, fading out to 40 times that.
		var siren = Host.GetSoundEvent( "Sfx/alarm.ogg", 1, 0.67f, 9.4f * 40 * SboxSpace.InchesPerMetre, 9.4f * SboxSpace.InchesPerMetre );
		if ( siren is not null )
		{
			var sound = new GameObject( go, true, "sound" );
			var point = sound.AddComponent<SoundPointComponent>();
			point.SoundEvent = siren;
			point.PlayOnStart = true;
		}

		go.Enabled = true;
	}

	/// <summary>
	/// A placed scene that spins (Rotator_Y.gd: the Fatberg Casino's signs), in the materials this level gives it.
	/// </summary>
	bool BuildSpinner( LevelInstance instance, Transform transform, GameObject parent )
	{
		if ( SpinnerModel( instance, $"{Path}/spinner/{instance.NodePath}.vmdl" ) is not { } model )
			return false;

		var go = new GameObject( false, instance.Name ?? "spinner" ) { Parent = parent, WorldTransform = transform };
		go.AddComponent<ModelRenderer>().Model = model;
		var collider = go.AddComponent<ModelCollider>();
		collider.Model = model;
		collider.Static = false;
		go.AddComponent<CrueltySquadRotator>().Speed = -(instance.SpinSpeed ?? 1) * 180f / MathF.PI;
		go.Enabled = true;
		return true;
	}

	Model SpinnerModel( LevelInstance instance, string name ) =>
		PropModels.Build( Host, name, PropAssembler.Assemble( Host.GodotFiles, instance.ScenePath, instance.Overrides ), movable: true );

	int BuildInstances( LevelDescription level )
	{
		var placedProps = 0;
		var placedNpcs = 0;
		var props = new GameObject( true, "props" );
		var npcs = new GameObject( true, "npcs" );
		var spawned = false;

		foreach ( var instance in level.Instances )
		{
			var transform = PropModels.ToSbox( instance.Transform );

			if ( IsPlayerStart( instance.ScenePath ) )
			{
				var spawn = new GameObject( true, "player start" );
				spawn.WorldPosition = transform.Position;
				// The player scene's root faces Godot -Z, but the game starts players looking the other way, into the level.
				spawn.WorldRotation = Rotation.FromYaw( transform.Rotation.Yaw() + 180 );
				spawn.AddComponent<SpawnPoint>();
				spawned = true;
				continue;
			}

			// Food: random_food.tscn is chips, a can or a pizza slice, or (half the time) nothing, as Random_Mesh.gd picks.
			var scene = GodotPath.Normalize( instance.ScenePath );
			if ( scene.Equals( RandomFood, StringComparison.OrdinalIgnoreCase ) )
			{
				if ( Random.Shared.Int( 0, 1 ) == 0 )
					continue;
				scene = FoodVariants[Random.Shared.Int( 0, FoodVariants.Length - 1 )];
			}

			var food = FoodVariants.Contains( scene, StringComparer.OrdinalIgnoreCase );

			// Drivable vehicles (new_vehicle.gd): the car in Paradise and the last bonus level, the forklift in Sin Space.
			if ( VehicleInfo.IsDrivable( scene ) )
			{
				var vehicle = new GameObject( false, instance.Name ?? "vehicle" ) { Parent = props, WorldTransform = transform };
				if ( Host.BuildVehicle( vehicle, scene ) )
				{
					vehicle.Enabled = true;
					placedProps++;
				}
				else
				{
					vehicle.Destroy();
				}
				continue;
			}

			// Enemies and civilians (Entities/Enemies/E_*.tscn).
			if ( Host.IsNpcScene( scene ) )
			{
				var npc = new GameObject( false, instance.Name ?? "npc" ) { Parent = npcs, WorldTransform = transform.WithScale( 1 ) };
				if ( Host.BuildNpc( npc, scene, instance.Properties ) )
				{
					npc.Enabled = true;
					placedNpcs++;
				}
				else
				{
					npc.Destroy();
				}
				continue;
			}

			if ( scene.Equals( CopLight, StringComparison.OrdinalIgnoreCase ) )
			{
				BuildCopLight( instance, transform, props );
				placedProps++;
				continue;
			}

			if ( instance.SpinSpeed is not null )
			{
				if ( BuildSpinner( instance, transform, props ) )
					placedProps++;
				continue;
			}

			if ( !food && !Host.IsPropScene( scene ) )
				continue; // effects and scripted objects come later

			// Loading by mount path (not building directly) gives the model the name the engine can find it by again.
			var model = Model.Load( $"mount://{Host.Ident}/{scene}.vmdl" );
			if ( model is null || model.IsError )
				continue;

			var go = new GameObject( false, instance.Name ?? "prop" ) { Parent = props, WorldTransform = transform };
			if ( !food && Host.IsGasProp( scene ) )
			{
				// The toilet: loose, and full of toxic gas that comes out when it's shot or thrown.
				Host.BuildGasProp( go, model );
			}
			else if ( food || Host.IsDynamicProp( scene ) )
			{
				// Physics props settle onto whatever is under them (the game's sit a little above the floor).
				var prop = go.AddComponent<Prop>( false );
				prop.Model = model;
				prop.StartAsleep = false;
				prop.Enabled = true;
			}
			else
			{
				// Trees, bushes and fixtures don't move in the game: drawn and solid, but fixed in place. Billboard meshes
				// (the trees' leaves) are split off and turned to face the camera.
				var fixedProp = Host.GetFixedProp( scene, _fixedProps, Path );
				var solid = fixedProp is null ? model : fixedProp.Model;
				if ( solid is not null )
				{
					go.AddComponent<ModelRenderer>().Model = solid;
					var collider = go.AddComponent<ModelCollider>();
					collider.Model = solid;
					collider.Static = true;
				}

				if ( fixedProp is { Billboards.Count: > 0 } )
				{
					var turner = go.AddComponent<CrueltySquadBillboards>();
					foreach ( var (leafModel, centre) in fixedProp.Billboards )
					{
						var leaf = new GameObject( go, true, "billboard" );
						leaf.LocalPosition = centre;
						leaf.AddComponent<ModelRenderer>().Model = leafModel;
						turner.Billboards.Add( leaf );
					}
				}
			}
			go.Enabled = true;

			if ( scene.Equals( Speaker, StringComparison.OrdinalIgnoreCase ) )
			{
				// Speaker.tscn carries an Ambience_Emitter: the mall music (mall_ambient.ogg) from the speaker, heard
				// up to 30 m away (max_db 1.1).
				var music = Host.GetSoundEvent( "Sfx/Music/mall_ambient.ogg", MathF.Pow( 10, 1.102f / 20 ), 1, 30 * SboxSpace.InchesPerMetre, 9.4f * SboxSpace.InchesPerMetre );
				if ( music is not null )
				{
					var emitter = new GameObject( go, true, "Ambience_Emitter" );
					var point = emitter.AddComponent<SoundPointComponent>();
					point.SoundEvent = music;
					point.PlayOnStart = true;
					point.Repeat = true;
					point.MinRepeatTime = 0;
					point.MaxRepeatTime = 0;
				}
			}

			if ( food )
			{
				// Berries.gd with healing on: +5 health, and the player's health sound (SFX/Health).
				var eat = go.AddComponent<CrueltySquadFood>();
				eat.HealAmount = 5;
				eat.EatSound = Host.GetSoundEvent( "Sfx/UI/implant_unequip.wav", MathF.Pow( 10, 1f / 20 ), 0.75f, 0 );
			}
			go.Enabled = true;
			placedProps++;
		}

		if ( !spawned )
		{
			// Without a player start, drop players above the middle of the level geometry.
			var points = level.Brushes.SelectMany( b => b.Geometry.Parts ).SelectMany( p => p.Positions ).Select( PropModels.ToSbox ).ToList();
			if ( points.Count > 0 )
			{
				var bounds = BBox.FromPoints( points );
				var spawn = new GameObject( true, "player start" );
				spawn.WorldPosition = bounds.Center.WithZ( bounds.Maxs.z );
				spawn.AddComponent<SpawnPoint>();
			}
		}

		if ( placedNpcs > 0 )
			Log.Info( $"Cruelty Squad: {placedNpcs} NPCs placed" );

		return placedProps;
	}

	static bool IsPlayerStart( string scenePath )
	{
		var name = System.IO.Path.GetFileNameWithoutExtension( scenePath ?? "" );
		return name.Equals( "Player", StringComparison.OrdinalIgnoreCase ) || name.StartsWith( "Player_", StringComparison.OrdinalIgnoreCase );
	}
}

/// <summary>One of a level's own models, built again when s&box asks for it by name (GodotLevelLoader.ResolveChild).</summary>
sealed class LevelModelLoader( string key ) : ResourceLoader<CrueltySquadMount>
{
	protected override object Load() => (Parent as GodotLevelLoader)?.RebuildModel( key, Path );
}
