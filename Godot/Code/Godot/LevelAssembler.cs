using System;

namespace CrueltySquad.Godot;

/// <summary>A group of level geometry: one Qodot map entity (worldspawn, a door, water...) or loose meshes.</summary>
public sealed class LevelBrush
{
	/// <summary>Node name, e.g. <c>entity_6_Door</c>.</summary>
	public string Name { get; init; }

	/// <summary>Qodot class name, e.g. <c>worldspawn</c>, <c>Door</c>, <c>Water</c>; <c>misc</c> for meshes outside the map.</summary>
	public string ClassName { get; init; }

	public PropGeometry Geometry { get; } = new();

	/// <summary>Where the entity node sits (its origin, which scripts like Rotator_Y.gd turn around), in scene space.</summary>
	public GdVector3 Origin { get; set; }

	/// <summary>The entity node's own properties (e.g. a rotator's rotation_speed).</summary>
	public Dictionary<string, object> Properties { get; set; } = [];

	/// <summary>Collision shapes of Area entities (e.g. a <c>Switch</c>'s trigger volume): they aren't solid, but say where the entity reaches.</summary>
	public PropGeometry AreaShapes { get; } = new();
}

/// <summary>A scene instanced into the level (prop, pickup, enemy, player start), with its transform.</summary>
public sealed class LevelInstance
{
	public string Name { get; init; }
	public string ScenePath { get; init; }
	public GdTransform Transform { get; init; }
	public Dictionary<string, object> Properties { get; init; }

	/// <summary>Its node's path in the level, unlike its name the only one.</summary>
	public string NodePath { get; init; }

	/// <summary>What the level changes on nodes inside the scene, or null.</summary>
	public SceneOverrides Overrides { get; set; }

	/// <summary>
	/// For a scene whose root runs Rotator_Y.gd (fatberg.tscn, the casino's signs): the radians a second it turns, as
	/// the level or the scene sets it. Null for one that doesn't.
	/// </summary>
	public float? SpinSpeed { get; init; }
}

public enum LevelLightKind { Directional, Omni, Spot }

public sealed class LevelLight
{
	public string Name { get; init; }
	public LevelLightKind Kind { get; init; }
	public GdTransform Transform { get; init; }
	public GdColor Color { get; init; }
	public float Energy { get; init; }

	/// <summary>Range in metres (omni and spot).</summary>
	public float Range { get; init; }

	/// <summary>Spot cone half-angle in degrees.</summary>
	public float SpotAngle { get; init; }

	public bool Shadows { get; init; }

	/// <summary>Godot's light_negative: the light takes away instead of adding.</summary>
	public bool Negative { get; init; }

	/// <summary>Game path of the light's script (Levels/strobe.gd, Scripts/Night_Cycle.gd...), if any.</summary>
	public string Script { get; init; }

	/// <summary>The light node's own properties (the night cycle's permanight, darkness, min_light).</summary>
	public Dictionary<string, object> Properties { get; init; } = [];

	/// <summary>Direction the light travels (its node's -Z axis), Godot space.</summary>
	public GdVector3 Direction => GodotMesh.Normalize( new GdVector3( -Transform.Basis.Row0.Z, -Transform.Basis.Row1.Z, -Transform.Basis.Row2.Z ) );
}

/// <summary>A sound the level plays by itself: an ambience emitter or an auto-playing AudioStreamPlayer.</summary>
public sealed class LevelSound
{
	public string Name { get; init; }

	/// <summary>Game path of the audio stream, e.g. <c>Sfx/Environment/hummer.ogg</c>.</summary>
	public string Stream { get; init; }

	public GdTransform Transform { get; init; }

	/// <summary>Positional (AudioStreamPlayer3D) or everywhere at once (AudioStreamPlayer).</summary>
	public bool Positional { get; init; }

	/// <summary>Volume in decibels (unit_db for 3D players, volume_db for 2D ones), capped by max_db.</summary>
	public float VolumeDb { get; init; }

	/// <summary>Godot's unit_size: the distance in metres over which a 3D sound starts to fade.</summary>
	public float UnitSize { get; init; } = 1;

	/// <summary>Distance in metres beyond which a 3D sound is silent; 0 means no limit.</summary>
	public float MaxDistance { get; init; }

	public float Pitch { get; init; } = 1;
}

/// <summary>What a level's WorldEnvironment asks for.</summary>
public sealed class LevelEnvironment
{
	/// <summary>Godot background mode: 0 clear colour, 1 custom colour, 2 sky, 3 colour + sky, 4 canvas, 5 camera feed.</summary>
	public int BackgroundMode { get; set; }
	public GdColor BackgroundColor { get; set; } = new( 0, 0, 0, 1 );

	/// <summary>Game path of the panorama sky texture, if the background is a PanoramaSky.</summary>
	public string SkyPanorama { get; set; }
	public GdBasis SkyOrientation { get; set; } = GdMath.Identity.Basis;
	public float SkyEnergy { get; set; } = 1;

	public GdColor AmbientColor { get; set; } = new( 0, 0, 0, 1 );
	public float AmbientEnergy { get; set; } = 1;

	/// <summary>The sky_rotator script's speed in radians per second (its default is 0.05), and whether it turns around X instead of Y.</summary>
	public float SkyRotationSpeed { get; set; } = 0.05f;
	public bool SkyRotatesAroundX { get; set; }

	public bool FogEnabled { get; set; }
	public GdColor FogColor { get; set; } = new( 0.5f, 0.6f, 0.7f, 1 );
	public float FogBegin { get; set; } = 10;
	public float FogEnd { get; set; } = 100;

	/// <summary>
	/// Godot's height fog: max(depth fog, pow(smoothstep(min, max, y), curve)) by the surface's world height alone. With
	/// min above max (Alpine Hospitality) it thickens going down.
	/// </summary>
	public bool FogHeightEnabled { get; set; }
	public float FogHeightMin { get; set; }
	public float FogHeightMax { get; set; } = 100;
	public float FogHeightCurve { get; set; } = 1;

	/// <summary>Godot's screen-space reflections (ss_reflections_enabled), on in about half the levels.</summary>
	public bool ScreenSpaceReflections { get; set; }
}

/// <summary>Everything in a level scene that carries over to s&box.</summary>
public sealed class LevelDescription
{
	public string ScenePath { get; init; }
	public List<LevelBrush> Brushes { get; } = [];
	public List<LevelInstance> Instances { get; } = [];
	public List<LevelLight> Lights { get; } = [];
	public List<LevelSound> Sounds { get; } = [];
	public LevelEnvironment Environment { get; set; }
	public List<string> Warnings { get; } = [];
}

/// <summary>
/// Reads a Cruelty Squad level (<c>Levels/Level1.tscn</c>): Qodot-built brush geometry and collision grouped
/// per map entity, instanced scenes with their transforms, lights and the world environment.
/// </summary>
public static class LevelAssembler
{
	public static LevelDescription Assemble( GodotResources resources, string scenePath )
	{
		var level = new LevelDescription { ScenePath = GodotPath.Normalize( scenePath ) };

		if ( resources.Load( scenePath ) is not TextResource scene )
		{
			level.Warnings.Add( $"{scenePath}: not a text scene" );
			return level;
		}

		var transforms = new Dictionary<string, GdTransform>();
		var hidden = new HashSet<string>();
		var bodyType = new Dictionary<string, string>();
		var brushes = new Dictionary<string, LevelBrush>();
		var instances = new Dictionary<string, LevelInstance>();
		string qodotRoot = null;

		foreach ( var node in scene.Nodes )
		{
			var path = node.Path;
			var parentPath = node.Parent;

			GdTransform world;
			if ( parentPath is null )
			{
				world = GdMath.Identity;
			}
			else
			{
				var parentWorld = transforms.TryGetValue( parentPath, out var pw ) ? pw : GdMath.Identity;
				var local = node["transform"] is GdTransform t ? t : GdMath.Identity;
				world = GdMath.Multiply( parentWorld, local );
			}

			transforms[path] = world;

			if ( parentPath is not null && hidden.Contains( parentPath ) || node["visible"] is false )
			{
				hidden.Add( path );
				continue;
			}

			var inheritedBody = parentPath is not null && bodyType.TryGetValue( parentPath, out var b ) ? b : null;
			bodyType[path] = node.Type is "KinematicBody" or "RigidBody" or "StaticBody" or "Area" or "VehicleBody" ? node.Type : inheritedBody;

			// The Qodot map node is the one whose children are "entity_N_class" nodes.
			if ( qodotRoot is null && node.Name is not null && node.Name.StartsWith( "entity_", StringComparison.Ordinal ) && parentPath is not null )
				qodotRoot = parentPath;

			// An entity node itself: remember its origin and settings on its brush.
			if ( qodotRoot is not null && parentPath == qodotRoot && node.Name is not null && node.Name.StartsWith( "entity_", StringComparison.Ordinal ) )
			{
				var entity = BrushFor( path, qodotRoot, brushes, level );
				entity.Origin = world.Origin;
				entity.Properties = node.Properties;
			}

			if ( node.Instance is { External: true } instance )
			{
				// Scenes whose root is a sound player (the game's Ambience_Emitter) become level sounds,
				// with the instance's overrides applied over the scene's own settings.
				if ( resources.Load( instance.Path ) is TextResource { Nodes.Count: > 0 } instanced
					&& instanced.Nodes[0].Type is "AudioStreamPlayer3D" or "AudioStreamPlayer" )
				{
					var merged = new Dictionary<string, object>( instanced.Nodes[0].Properties );
					foreach ( var (key, value) in node.Properties ) merged[key] = value;

					if ( ReadSound( node.Name, instanced.Nodes[0].Type, merged, world ) is { } emitter )
						level.Sounds.Add( emitter );
					continue;
				}

				instances[path] = new LevelInstance
				{
					Name = node.Name,
					NodePath = path,
					ScenePath = instance.Path,
					Transform = world,
					Properties = node.Properties,
					SpinSpeed = SpinSpeed( resources, instance.Path, node ),
				};
				level.Instances.Add( instances[path] );
				continue;
			}

			// No type and no scene: changes to a node inside a placed scene.
			if ( node.Type is null && parentPath is not null )
			{
				for ( var outer = parentPath; outer is not null; outer = outer.LastIndexOf( '/' ) is > 0 and var cut ? outer[..cut] : null )
				{
					if ( !instances.TryGetValue( outer, out var owner ) )
						continue;
					owner.Overrides ??= new SceneOverrides( scene, level.ScenePath );
					owner.Overrides.Nodes[path[(outer.Length + 1)..]] = node;
					break;
				}
				continue;
			}

			switch ( node.Type )
			{
				case "MeshInstance":
					PropAssembler.AddMeshInstance( resources, scene, level.ScenePath, node, world, BrushFor( path, qodotRoot, brushes, level ).Geometry );
					break;

				case "CollisionShape":
					if ( node["disabled"] is true )
						break;
					if ( bodyType[path] is "Area" )
					{
						PropAssembler.AddCollisionShape( resources, scene, node, world, BrushFor( path, qodotRoot, brushes, level ).AreaShapes );
						break;
					}
					PropAssembler.AddCollisionShape( resources, scene, node, world, BrushFor( path, qodotRoot, brushes, level ).Geometry );
					break;

				case "DirectionalLight":
				case "OmniLight":
				case "SpotLight":
					level.Lights.Add( ReadLight( node, world ) );
					break;

				case "AudioStreamPlayer":
				case "AudioStreamPlayer3D":
					if ( ReadSound( node.Name, node.Type, node.Properties, world ) is { } sound )
						level.Sounds.Add( sound );
					break;

				case "WorldEnvironment":
					if ( node["environment"] is GdResourceRef envRef && resources.Resolve( scene, envRef ) is ({ } env, var envFile) )
					{
						level.Environment = ReadEnvironment( resources, envFile, env );
						level.Environment.SkyRotationSpeed = node["rotation_speed"] switch { float f => f, int i => i, _ => 0.05f };
						level.Environment.SkyRotatesAroundX = node["z"] is true;
					}
					break;
			}
		}

		foreach ( var brush in level.Brushes )
			level.Warnings.AddRange( brush.Geometry.Warnings );

		return level;
	}

	static float? SpinSpeed( GodotResources resources, string scenePath, SceneNode placed )
	{
		if ( resources.Load( scenePath ) is not TextResource { Nodes.Count: > 0 } scene
			|| scene.Nodes[0]["script"] is not GdResourceRef { External: true, Path: { } script }
			|| !script.EndsWith( "/Rotator_Y.gd", StringComparison.OrdinalIgnoreCase ) )
			return null;
		return (placed["rotation_speed"] ?? scene.Nodes[0]["rotation_speed"]) switch
		{
			double d => (float)d,
			float f => f,
			long l => l,
			int i => i,
			_ => 1,
		};
	}

	/// <summary>The brush a node's geometry belongs to: its Qodot entity, or "misc" for meshes outside the map.</summary>
	static LevelBrush BrushFor( string path, string qodotRoot, Dictionary<string, LevelBrush> brushes, LevelDescription level )
	{
		string name = "misc", className = "misc";

		if ( qodotRoot is not null && path.StartsWith( qodotRoot + "/", StringComparison.Ordinal ) )
		{
			var rest = path[(qodotRoot.Length + 1)..];
			var slash = rest.IndexOf( '/' );
			name = slash >= 0 ? rest[..slash] : rest;
			className = EntityClass( name );
		}

		if ( !brushes.TryGetValue( name, out var brush ) )
		{
			brush = new LevelBrush { Name = name, ClassName = className };
			brushes[name] = brush;
			level.Brushes.Add( brush );
		}

		return brush;
	}

	/// <summary><c>entity_6_Door</c> becomes <c>Door</c>.</summary>
	static string EntityClass( string nodeName )
	{
		var parts = nodeName.Split( '_', 3 );
		return parts.Length == 3 && parts[0] == "entity" ? parts[2] : nodeName;
	}

	static LevelLight ReadLight( SceneNode node, GdTransform world )
	{
		float F( string key, float fallback ) => node[key] switch { float f => f, int i => i, double d => (float)d, long l => l, _ => fallback };

		return new LevelLight
		{
			Name = node.Name,
			Kind = node.Type switch { "DirectionalLight" => LevelLightKind.Directional, "SpotLight" => LevelLightKind.Spot, _ => LevelLightKind.Omni },
			Transform = world,
			Color = node["light_color"] is GdColor c ? c : new GdColor( 1, 1, 1, 1 ),
			Energy = F( "light_energy", 1 ),
			Range = node.Type == "SpotLight" ? F( "spot_range", 5 ) : F( "omni_range", 5 ),
			SpotAngle = F( "spot_angle", 45 ),
			Shadows = node["shadow_enabled"] is true,
			Negative = node["light_negative"] is true,
			Script = node["script"] is GdResourceRef { External: true, Path: { } script } ? GodotPath.Normalize( script ) : null,
			Properties = node.Properties,
		};
	}

	/// <summary>A sound player that starts by itself; players that scripts trigger later are left out.</summary>
	static LevelSound ReadSound( string name, string type, Dictionary<string, object> properties, GdTransform world )
	{
		if ( properties.GetValueOrDefault( "autoplay" ) is not true )
			return null;

		if ( properties.GetValueOrDefault( "stream" ) is not GdResourceRef { External: true, Path: { } stream } )
			return null;

		float F( string key, float fallback ) => properties.GetValueOrDefault( key ) switch
		{
			float f => f,
			int i => i,
			double d => (float)d,
			long l => l,
			_ => fallback,
		};

		var positional = type == "AudioStreamPlayer3D";
		var volume = positional ? MathF.Min( F( "unit_db", 0 ), F( "max_db", 3 ) ) : F( "volume_db", 0 );

		return new LevelSound
		{
			Name = name,
			Stream = stream,
			Transform = world,
			Positional = positional,
			VolumeDb = volume,
			UnitSize = F( "unit_size", 1 ),
			MaxDistance = F( "max_distance", 0 ),
			Pitch = F( "pitch_scale", 1 ),
		};
	}

	static LevelEnvironment ReadEnvironment( GodotResources resources, IGodotResourceFile file, GdResource env )
	{
		var result = new LevelEnvironment
		{
			BackgroundMode = env.GetInt( "background_mode" ),
			BackgroundColor = env.Get( "background_color", new GdColor( 0, 0, 0, 1 ) ),
			SkyOrientation = env.Get( "background_sky_orientation", GdMath.Identity.Basis ),
			SkyEnergy = env.GetFloat( "background_energy", 1 ),
			AmbientColor = env.Get( "ambient_light_color", new GdColor( 0, 0, 0, 1 ) ),
			AmbientEnergy = env.GetFloat( "ambient_light_energy", 1 ),
			FogEnabled = env.GetBool( "fog_enabled" ),
			FogColor = env.Get( "fog_color", new GdColor( 0.5f, 0.6f, 0.7f, 1 ) ),
			FogBegin = env.GetFloat( "fog_depth_begin", 10 ),
			FogEnd = env.GetFloat( "fog_depth_end", 100 ),
			FogHeightEnabled = env.GetBool( "fog_height_enabled" ),
			FogHeightMin = env.GetFloat( "fog_height_min", 0 ),
			FogHeightMax = env.GetFloat( "fog_height_max", 100 ),
			FogHeightCurve = env.GetFloat( "fog_height_curve", 1 ),
			ScreenSpaceReflections = env.GetBool( "ss_reflections_enabled" ),
		};

		if ( env["background_sky"] is GdResourceRef skyRef && resources.Resolve( file, skyRef ).Resource is { Type: "PanoramaSky" } sky
			&& sky["panorama"] is GdResourceRef { External: true, Path: { } panorama } )
		{
			result.SkyPanorama = panorama;
		}

		return result;
	}

	/// <summary>Reads the mission name from a level's JSON (<c>Levels/Level1.json</c>), or null.</summary>
	public static string ReadTitle( string json )
	{
		if ( json is null )
			return null;

		var key = json.IndexOf( "\"name\"", StringComparison.Ordinal );
		if ( key < 0 ) return null;

		var colon = json.IndexOf( ':', key );
		var start = colon < 0 ? -1 : json.IndexOf( '"', colon );
		if ( start < 0 ) return null;

		var sb = new System.Text.StringBuilder();
		for ( var i = start + 1; i < json.Length; i++ )
		{
			var c = json[i];
			if ( c == '"' ) return sb.ToString();
			if ( c == '\\' && i + 1 < json.Length ) { i++; c = json[i] switch { 'n' => '\n', 't' => '\t', var other => other }; }
			sb.Append( c );
		}

		return null;
	}
}

/// <summary>
/// Which music each level plays, following the game's Game_Manager: every level has a song, and the Training
/// level and Level1 also have an ambience track. The game crossfades between the two with the amount of combat,
/// so with nothing fighting you hear the ambience where there is one, and the song everywhere else.
/// </summary>
public static class LevelMusic
{
	// Game_Manager's LEVELS, LEVEL_SONGS and LEVEL_AMBIENCE, in its order.
	static readonly (string Level, string Song, string Ambience)[] Table =
	[
		("Training_Level", "hqfight", "hq"),
		("Level1", "level5", "title"),
		("Level2", "level2", null),
		("Level3", "space", null),
		("Level4", "level4", null),
		("Level5", "harpsimall", null),
		("Level6", "apartment", null),
		("Level7", "ship", null),
		("Level8", "swamptune", null),
		("Level9", "casino", null),
		("Level10", "castle", null),
		("Level11", "officemachines", null),
		("Level12", "punishment", null),
		("Bonus1", "darkworld", null),
		("Bonus2", "ship", null),
		("Bonus3", "cave", null),
		("Bonus4", "clubambience2", null),
		("Bonus5", "village", null),
		("BonusEND", "final", null),
	];

	/// <summary>Game path of the track a level plays when nothing is happening (<c>Sfx/Music/ship.ogg</c>), or null.</summary>
	public static string For( string levelPath )
	{
		var name = GodotPath.Normalize( levelPath );
		name = name[(name.LastIndexOf( '/' ) + 1)..];
		var dot = name.LastIndexOf( '.' );
		if ( dot > 0 ) name = name[..dot];

		foreach ( var (level, song, ambience) in Table )
		{
			if ( level.Equals( name, StringComparison.OrdinalIgnoreCase ) )
				return $"Sfx/Music/{ambience ?? song}.ogg";
		}

		return null;
	}
}

/// <summary>Turns an equirectangular panorama into the six faces of an s&box sky cube map.</summary>
public static class SkyCube
{
	/// <summary>
	/// Returns RGBA8 data for faces +X, -X, +Y, -Y, +Z, -Z (the graphics API's order), each <paramref name="size"/>
	/// squared, sampled from <paramref name="panorama"/> with Godot's PanoramaSky mapping and orientation.
	/// </summary>
	public static byte[] FromPanorama( byte[] panorama, int width, int height, int size, GdBasis orientation )
	{
		var face = size * size * 4;
		var data = new byte[face * 6];

		// The orientation rotates the sky; sampling uses its inverse (transpose for a rotation).
		var inverse = new GdBasis(
			new GdVector3( orientation.Row0.X, orientation.Row1.X, orientation.Row2.X ),
			new GdVector3( orientation.Row0.Y, orientation.Row1.Y, orientation.Row2.Y ),
			new GdVector3( orientation.Row0.Z, orientation.Row1.Z, orientation.Row2.Z ) );

		for ( var f = 0; f < 6; f++ )
		{
			for ( var y = 0; y < size; y++ )
			{
				for ( var x = 0; x < size; x++ )
				{
					var sc = 2f * (x + 0.5f) / size - 1f;
					var tc = 2f * (y + 0.5f) / size - 1f;

					// Cube map face convention: direction for each face pixel, in s&box world space.
					var (dx, dy, dz) = f switch
					{
						0 => (1f, -tc, -sc),
						1 => (-1f, -tc, sc),
						2 => (sc, 1f, tc),
						3 => (sc, -1f, -tc),
						4 => (sc, -tc, 1f),
						_ => (-sc, -tc, -1f),
					};

					// s&box (X forward, Y left, Z up) to Godot (X right, Y up, -Z forward).
					var godot = GodotMesh.Normalize( new GdVector3( -dy, dz, -dx ) );
					var n = GdMath.Rotate( inverse, godot );

					var u = MathF.Atan2( n.X, n.Z );
					if ( u < 0 ) u += MathF.Tau;
					u /= MathF.Tau;
					var v = MathF.Acos( Math.Clamp( n.Y, -1f, 1f ) ) / MathF.PI;

					var px = Math.Clamp( (int)(u * width), 0, width - 1 );
					var py = Math.Clamp( (int)(v * height), 0, height - 1 );
					var src = (py * width + px) * 4;
					var dst = f * face + (y * size + x) * 4;

					data[dst] = panorama[src];
					data[dst + 1] = panorama[src + 1];
					data[dst + 2] = panorama[src + 2];
					data[dst + 3] = 255;
				}
			}
		}

		return data;
	}
}
