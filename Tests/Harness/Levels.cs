using System;
using CrueltySquad.Godot;

/// <summary>Assembles every level and reports what it contains, checking geometry, references and the sky.</summary>
static class Levels
{
	static readonly Dictionary<string, int> tallies = new();
	static void Tally( string k, int n ) => tallies[k] = tallies.GetValueOrDefault( k ) + n;

	public static void Run( PckArchive pack, GodotCatalog catalog, List<string> failures )
	{
		var resources = new GodotResources( pack, catalog );
		var propScenes = new HashSet<string>( PropScenes.Find( pack ), StringComparer.OrdinalIgnoreCase );
		var levels = pack.Entries.Where( e => e.Path.StartsWith( "Levels/" ) && e.Path.EndsWith( ".tscn" ) ).Select( e => e.Path ).OrderBy( p => p ).ToList();

		Console.WriteLine( $"Levels: {levels.Count}" );
		Console.WriteLine( "  level                      ms  brushes  verts   hulls  props skip spawn lights  fog  sky                         title" );

		var skipped = new Dictionary<string, int>();
		var blendModes = new Dictionary<string, int>();
		var missingSounds = new HashSet<string>();
		int totalSounds = 0, positional = 0, doors = 0, elevators = 0;
		var warnings = new Dictionary<string, int>();

		foreach ( var path in levels )
		{
			try
			{
				var timer = System.Diagnostics.Stopwatch.StartNew();
				var level = LevelAssembler.Assemble( resources, path );
				var ms = timer.ElapsedMilliseconds;

				var verts = level.Brushes.Sum( b => b.Geometry.VertexCount );
				var hulls = level.Brushes.Sum( b => b.Geometry.Colliders.Count );
				int props = 0, skip = 0, spawns = 0;

				foreach ( var i in level.Instances )
				{
					var name = Path.GetFileNameWithoutExtension( i.ScenePath ?? "" );
					if ( name == "Player" || name.StartsWith( "Player_" ) ) spawns++;
					else if ( propScenes.Contains( i.ScenePath ) ) props++;
					else
					{
						skip++;
						var folder = i.ScenePath is null ? "?" : string.Join( "/", i.ScenePath.Split( '/' ).Take( 2 ) );
						skipped[folder] = skipped.GetValueOrDefault( folder ) + 1;
					}
				}

				foreach ( var snd in level.Sounds )
				{
					totalSounds++;
					if ( snd.Positional ) positional++;
					if ( catalog.Find( snd.Stream ) is not { Kind: GodotAssetKind.Sound } ) missingSounds.Add( snd.Stream );
				}
				foreach ( var sw in level.Brushes.Where( b => b.ClassName == "Switch" ) )
				{
					var pts = sw.AreaShapes.Colliders.SelectMany( c => c.Points ?? [c.Center] ).ToList();
					if ( pts.Count == 0 ) { Console.WriteLine( $"  SWITCH {path} {sw.Name}: no area shape ({sw.AreaShapes.Colliders.Count})" ); continue; }
					float mnx = pts.Min( q => q.X ) - 0.05f, mxx = pts.Max( q => q.X ) + 0.05f, mny = pts.Min( q => q.Y ) - 0.05f, mxy = pts.Max( q => q.Y ) + 0.05f, mnz = pts.Min( q => q.Z ) - 0.05f, mxz = pts.Max( q => q.Z ) + 0.05f;
					var hit = level.Brushes.Where( b => b.ClassName.Contains( "Door" ) && b.Geometry.Parts.SelectMany( q => q.Positions ).Any() ).Where( b =>
					{
						var ps = b.Geometry.Parts.SelectMany( q => q.Positions ).ToList();
						return ps.Max( q => q.X ) >= mnx && ps.Min( q => q.X ) <= mxx && ps.Max( q => q.Y ) >= mny && ps.Min( q => q.Y ) <= mxy && ps.Max( q => q.Z ) >= mnz && ps.Min( q => q.Z ) <= mxz;
					} ).Select( b => b.Name );
					Console.WriteLine( $"  SWITCH {path} {sw.Name}: size {mxx - mnx:0.0}x{mxy - mny:0.0}x{mxz - mnz:0.0} m, doors: {string.Join( ",", hit )}" );
				}
				foreach ( var b in level.Brushes )
				{
					if ( b.ClassName == "Env_Rotation_Y" )
						Console.WriteLine( $"  ROTATOR {path} {b.Name}: origin ({b.Origin.X:0.0},{b.Origin.Y:0.0},{b.Origin.Z:0.0}) parts {b.Geometry.Parts.Count} colliders {b.Geometry.Colliders.Count} tex {string.Join( ",", b.Geometry.Parts.Select( q => System.IO.Path.GetFileNameWithoutExtension( q.Material.AlbedoTexture ?? q.Material.Key ) ).Distinct() )} speed {(b.Properties.TryGetValue( "rotation_speed", out var rs ) ? rs : "default")}" );
					if ( b.ClassName == "Ladder" ) Tally( "ladder shapes", b.AreaShapes.Colliders.Count( c => c.Points is { Length: > 0 } ) );
					if ( b.ClassName.StartsWith( "Destructible" ) )
						foreach ( var part in b.Geometry.Parts ) Tally( $"destructible tex {System.IO.Path.GetFileNameWithoutExtension( part.Material.AlbedoTexture ?? part.Material.Key )} blend{part.Material.BlendMode}", 1 );
					foreach ( var part in b.Geometry.Parts )
					{
						if ( part.Material.RippleAmplitude.X != 0 || part.Material.AlphaFromColor != 0 ) Tally( $"ripple {part.Material.Key} amp {part.Material.RippleAmplitude.X},{part.Material.RippleAmplitude.Y} f{part.Material.RippleFrequency} s{part.Material.RippleSpeed} p{part.Material.RipplePhase} alpha{part.Material.AlphaFromColor} translucent={part.Material.IsTranslucent} in {b.ClassName}", 1 );
						if ( part.Material.UvScroll.X != 0 || part.Material.UvScroll.Y != 0 ) Tally( $"scrolling {part.Material.Key} {part.Material.UvScroll.X},{part.Material.UvScroll.Y} transparent={part.Material.IsTranslucent} in {b.ClassName}", 1 );
					}
				}
				doors += level.Brushes.Count( b => b.ClassName == "Door" );
				elevators += level.Brushes.Count( b => b.ClassName == "Elevator_Door" );

				foreach ( var brush in level.Brushes )
				foreach ( var part in brush.Geometry.Parts )
				{
					var m = part.Material;
					if ( m.IsTranslucent )
					{
						var kind = m.BlendMode switch { 1 => "additive", 2 => "subtract", 3 => "multiply", _ => "alpha" };
						blendModes[kind] = blendModes.GetValueOrDefault( kind ) + 1;
					}
					if ( part.Indices.Any( x => x < 0 || x >= part.Positions.Length ) ) failures.Add( $"level {path}: bad index in {brush.Name}" );
					if ( part.Material.AlbedoTexture is { } tex && catalog.Find( tex ) is null ) failures.Add( $"level {path}: missing texture {tex}" );
				}

				foreach ( var w in level.Warnings )
				{
					var key = System.Text.RegularExpressions.Regex.Replace( w, @"^[^:]*: ", "" );
					warnings[key] = warnings.GetValueOrDefault( key ) + 1;
				}

				var env = level.Environment;
				var sky = env?.SkyPanorama is { } pano ? (catalog.Find( pano ) is null ? "MISSING " + pano : Path.GetFileName( pano )) : env is null ? "(no env)" : $"mode {env.BackgroundMode}";
				if ( env?.SkyPanorama is { } p2 && catalog.Find( p2 ) is { } skyAsset )
				{
					// Exercise the cube projection on the real panorama.
					var tex = StreamTexture.Read( pack.Read( skyAsset.DataPath ) );
					if ( tex.BlockCompressed is { } bc )
					{
						var faces = SkyCube.FromPanorama( BlockDecoder.Decode( tex.Format, tex.Width, tex.Height, bc ), tex.Width, tex.Height, 64, env.SkyOrientation );
						if ( faces.Length != 64 * 64 * 4 * 6 ) failures.Add( $"level {path}: bad sky cube size" );
					}
					else if ( tex.EncodedImage is { } png )
					{
						var (w, h, rgba) = PngFile.Decode( png );
						SkyCube.FromPanorama( rgba, w, h, 64, env.SkyOrientation );
					}
				}

				var title = LevelAssembler.ReadTitle( pack.ReadText( Path.ChangeExtension( path, ".json" ) ) ) ?? "-";
				var lights = level.Lights.GroupBy( l => l.Kind ).Select( g => $"{g.Count()}{g.Key.ToString()[0]}" );
				Console.WriteLine( $"  {Path.GetFileNameWithoutExtension( path ),-24} {ms,5} {level.Brushes.Count,7} {verts,7} {hulls,6} {props,6} {skip,4} {spawns,5} {string.Join( "", lights ),6}  {(env?.FogEnabled == true ? "yes" : "no "),-4} {sky,-27} {title}" );
			}
			catch ( Exception e ) { failures.Add( $"level {path}: {e.GetType().Name}: {e.Message}" ); }
		}

		Console.WriteLine( $"  sounds: {totalSounds} ({positional} positional), missing streams: {missingSounds.Count} {string.Join( ", ", missingSounds.Take( 5 ) )}" );
		Console.WriteLine( $"  doors: {doors} kickable, {elevators} elevator doors" );
		foreach ( var (k, v) in tallies.OrderByDescending( kv => kv.Value ).Take( 40 ) ) Console.WriteLine( $"  TALLY {k}: {v}" );
		foreach ( var (scene, title) in VehicleInfo.Drivable )
		{
			var v = VehicleInfo.Read( resources, scene );
			string F( GdVector3 p ) => $"({p.X:0.00},{p.Y:0.00},{p.Z:0.00})";
			Console.WriteLine( v is null ? $"  VEHICLE {title}: unreadable" : $"  VEHICLE {title}: seat {F( v.Seat )} exit {F( v.Exit )} probes {v.GroundProbes.Count} [{string.Join( " ", v.GroundProbes.Select( F ) )}] max {v.MaxSpeed} engine {v.EngineSound} {v.EngineVolumeDb}dB unit {v.EngineUnitSize}" );
		}
		Console.WriteLine( $"  translucent level surfaces: {string.Join( ", ", blendModes.Select( kv => $"{kv.Value} {kv.Key}" ) )}" );
		Console.WriteLine( "  instances not placed yet, by folder: " + string.Join( ", ", skipped.OrderByDescending( kv => kv.Value ).Select( kv => $"{kv.Key} {kv.Value}" ) ) );
		foreach ( var (w, n) in warnings.OrderByDescending( kv => kv.Value ).Take( 10 ) ) Console.WriteLine( $"  warning x{n}: {w}" );
	}
}
