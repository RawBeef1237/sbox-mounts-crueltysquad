using System;

namespace CrueltySquad.Godot;

/// <summary>
/// The result of baking a level's lights: lightmap pages for the static brushes and an ambient-cube probe grid for
/// everything that moves. Everything here is in s&box axes (x forward, y left, z up) but metres.
/// </summary>
public sealed class LevelLighting
{
	/// <summary>Side of each square lightmap page, in luxels.</summary>
	public int PageSize { get; init; }

	/// <summary>Linear RGB per luxel (3 floats), one array per page.</summary>
	public List<float[]> Pages { get; } = [];

	/// <summary>Per lightmapped part: per triangle its lightmap page, and per triangle corner (Indices order) a texture coordinate on it.</summary>
	public Dictionary<PropPart, (int[] Pages, GdVector2[] Uv)> Charts { get; } = new();

	/// <summary>Probe grid bounds (s&box axes, metres); probe (x,y,z) sits at Min + Spacing * (index + 0.5).</summary>
	public GdVector3 GridMin { get; init; }
	public GdVector3 GridMax { get; init; }
	public int GridX { get; init; }
	public int GridY { get; init; }
	public int GridZ { get; init; }

	/// <summary>Per probe, six faces (+X, +Y, +Z, -X, -Y, -Z) of linear RGB: probe * 18 + face * 3 + channel.</summary>
	public float[] Probes { get; init; }

	public float LuxelSize { get; init; }
	public string Stats { get; set; }
}

/// <summary>
/// Bakes a Cruelty Squad level's lamps, sun and ambient light into a lightmap over every static surface and a grid of
/// light samples for models, as Quake's compilers do. The game lights its levels in real time (the BakedLightmap node in
/// each level was never baked), so the bake reproduces what Godot 3 draws: its falloffs and lambert, and shadows only from
/// lights with shadow_enabled. The levels' suns have none, so sunlight reaches indoors as it does in the game.
/// </summary>
public static class LevelLightBaker
{
	/// <summary>Runs a loop body for each index, in parallel where the host allows (s&box: Sandbox.Utility.Parallel.For).</summary>
	public static Action<int, int, Action<int>> ParallelFor { get; set; } = ( from, to, body ) =>
	{
		for ( var i = from; i < to; i++ ) body( i );
	};

	public const int PageSize = 2048;
	const int MaxPages = 6;
	const float StartLuxel = 0.5f;      // metres per luxel (Quake's 16 units)
	const float RayOffset = 0.02f;
	const float ProbeSpacing = 1.5f;
	const int MaxProbes = 160_000;

	/// <summary>Brush entities that move (doors, elevators and their doors, spinners): lit by the probes, not lightmapped.</summary>
	public static bool Moves( string className ) =>
		className is "Door" or "Elevator" or "Elevator_Door" or "Elevator_Door_Down" or "Elevator_Door_Switch_Exclusive" or "Env_Rotation_Y";

	/// <summary>Whether a static brush's part gets a lightmap: opaque or cut-out, lit, not a billboard.</summary>
	public static bool Lightmaps( PropPart part ) =>
		part.Indices is { Length: >= 3 } && part.Positions is { Length: > 0 } && !part.Material.IsTranslucent && !part.Material.Unshaded
		&& part.Material.BillboardMode == 0;

	/// <summary>Bakes a level: every lightmappable part of its static brushes.</summary>
	/// <param name="hour">The hour of the day (0-23) for the levels' night cycle, which tints the sun.</param>
	public static LevelLighting Bake( LevelDescription level, int hour = 12 )
	{
		var parts = level.Brushes.Where( b => !Moves( b.ClassName ) ).SelectMany( b => b.Geometry.Parts ).Where( Lightmaps ).ToList();
		return Bake( level, parts, [], hour );
	}

	public const string NightCycleScript = "Scripts/Night_Cycle.gd";
	public const string StrobeScript = "Levels/strobe.gd";

	/// <summary>
	/// Night_Cycle.gd, run by every level's sun: by the computer's clock, t is 1 at noon falling to 0.05 at midnight
	/// (1 - min(|12 - hour| / 12, 0.95)); the sun's colour becomes (k, k, 1) with k = clamp(t + 0.5, 0.8, 1), and the fog
	/// colour (and the background colour with it) is scaled by t.
	/// </summary>
	public static float NightCycleLight( int hour )
	{
		if ( hour == 0 ) hour = 24;
		return 1 - Math.Clamp( MathF.Abs( 12 - hour ) / 12f, 0, 0.95f );
	}

	public static float NightCycleSunTint( int hour ) => Math.Clamp( NightCycleLight( hour ) + 0.5f, 0.8f, 1 );

	/// <summary>
	/// The share of the bake that is the level's ambient light and its night-cycle sun, as baked (linear light; the
	/// direction towards the sun in s&box axes): what Night_Cycle's darkness turns off. A sun that casts shadows can't
	/// be taken back out of the lightmaps this way, so it's left out (zero).
	/// </summary>
	public static void Daylight( LevelDescription level, int hour, out GdVector3 ambient, out GdVector3 sun, out GdVector3 toSun )
	{
		ambient = level.Environment is { } env ? Scale( Linear( env.AmbientColor ), env.AmbientEnergy ) : new GdVector3( 0, 0, 0 );
		sun = new GdVector3( 0, 0, 0 );
		toSun = new GdVector3( 0, 0, 1 );
		var light = level.Lights.FirstOrDefault( l => l.Kind == LevelLightKind.Directional && l.Script == NightCycleScript );
		if ( light is null || light.Shadows || light.Negative )
			return;
		var k = NightCycleSunTint( hour );
		sun = Scale( Linear( new GdColor( k, k, 1, 1 ) ), light.Energy );
		toSun = Scale( Normalize( S( light.Direction ) ), -1 );
	}

	/// <param name="lightmapped">Brush parts to give lightmaps (they also cast shadows unless cut out).</param>
	/// <param name="occluders">Other parts that only cast shadows.</param>
	public static LevelLighting Bake( LevelDescription level, IReadOnlyList<PropPart> lightmapped, IReadOnlyList<PropPart> occluders, int hour = 12 )
	{

		// ---- Shadow casters
		var tris = new List<float>();
		void AddCasters( PropPart part )
		{
			if ( part.Material.AlphaScissor || part.Material.IsTranslucent )
				return;
			var p = part.Positions;
			for ( var t = 0; t + 2 < part.Indices.Length; t += 3 )
				for ( var k = 0; k < 3; k++ )
				{
					var v = S( p[part.Indices[t + k]] );
					tris.Add( v.X ); tris.Add( v.Y ); tris.Add( v.Z );
				}
		}
		foreach ( var part in lightmapped ) AddCasters( part );
		foreach ( var part in occluders ) AddCasters( part );
		var bvh = new Bvh( tris.ToArray() );

		var lights = Lights( level, hour );
		var ambient = level.Environment is { } env
			? Scale( Linear( env.AmbientColor ), env.AmbientEnergy )
			: new GdVector3( 0, 0, 0 );

		// ---- Charts: coplanar, connected triangles of a part share a block of luxels.
		var charts = new List<Chart>();
		foreach ( var part in lightmapped )
			BuildCharts( part, charts );

		// ---- Pack, coarsening the luxels until the level fits.
		var luxel = StartLuxel;
		List<int> pages;
		while ( true )
		{
			foreach ( var c in charts ) c.Measure( luxel );
			pages = Pack( charts );
			if ( pages.Count <= MaxPages || luxel > 8 )
				break;
			luxel *= 1.4f;
		}

		var result = new LevelLighting { PageSize = PageSize, LuxelSize = luxel, Probes = null };
		for ( var i = 0; i < pages.Count; i++ )
			result.Pages.Add( new float[PageSize * PageSize * 3] );

		// ---- Light every luxel.
		var luxels = charts.Sum( c => (long)c.W * c.H );
		ParallelFor( 0, charts.Count, ci =>
		{
			var chart = charts[ci];
			var page = result.Pages[chart.Page];
			var color = new GdVector3[chart.W * chart.H];

			for ( var y = 0; y < chart.H; y++ )
				for ( var x = 0; x < chart.W; x++ )
				{
					// The luxel's centre on the plane, pulled onto the nearest triangle if it lies outside them all.
					var u = (chart.MinU + x - 1) * chart.Luxel;
					var v = (chart.MinV + y - 1) * chart.Luxel;
					chart.Closest( ref u, ref v );
					var point = Add( chart.PointOnPlane( u, v ), Scale( chart.Normal, RayOffset ) );
					var c = Shade( point, chart.Normal, ambient, lights, bvh );
					color[y * chart.W + x] = c;
				}

			for ( var y = 0; y < chart.H; y++ )
				for ( var x = 0; x < chart.W; x++ )
				{
					var c = color[y * chart.W + x];
					var o = ((chart.Y + y) * PageSize + chart.X + x) * 3;
					page[o] = c.X; page[o + 1] = c.Y; page[o + 2] = c.Z;
				}
		} );

		// ---- Texture coordinates per triangle corner.
		foreach ( var group in charts.GroupBy( c => c.Part ) )
		{
			var part = group.Key;
			var uv = new GdVector2[part.Indices.Length];
			var triPages = new int[part.Indices.Length / 3];
			Array.Fill( triPages, -1 );
			foreach ( var chart in group )
			{
				foreach ( var t in chart.Triangles )
				{
					triPages[t] = chart.Page;
					for ( var k = 0; k < 3; k++ )
					{
						var p = S( part.Positions[part.Indices[t * 3 + k]] );
						var (u, v) = chart.Project( p );
						var px = chart.X + 1 + (u / chart.Luxel - chart.MinU) + 0.5f;
						var py = chart.Y + 1 + (v / chart.Luxel - chart.MinV) + 0.5f;
						uv[t * 3 + k] = new GdVector2( px / PageSize, py / PageSize );
					}
				}
			}
			result.Charts[part] = (triPages, uv);
		}


		// ---- Probe grid for models.
		var probes = BakeProbes( lightmapped, ambient, lights, bvh, out var min, out var max, out var nx, out var ny, out var nz );

		return new LevelLighting
		{
			PageSize = PageSize,
			LuxelSize = luxel,
			GridMin = min,
			GridMax = max,
			GridX = nx,
			GridY = ny,
			GridZ = nz,
			Probes = probes,
			Stats = $"{lights.Count} lights, {bvh.TriangleCount} shadow triangles, {charts.Count} charts, {luxels} luxels at {luxel:0.##} m on {pages.Count} pages, {nx}x{ny}x{nz} probes",
		}.WithPages( result );
	}

	static LevelLighting WithPages( this LevelLighting target, LevelLighting source )
	{
		target.Pages.AddRange( source.Pages );
		foreach ( var (k, v) in source.Charts ) target.Charts[k] = v;
		return target;
	}

	// ------------------------------------------------------------------ lights

	enum Kind { Sun, Omni, Spot }

	sealed class Light
	{
		public Kind Kind;
		public GdVector3 Position, Direction, Color;
		public float Range, Cutoff;
		public bool Shadows;
	}

	static List<Light> Lights( LevelDescription level, int hour )
	{
		var list = new List<Light>();
		foreach ( var l in level.Lights )
		{
			var color = Scale( Linear( l.Color ), l.Energy );
			var sign = l.Negative ? -1f : 1f;

			if ( l.Kind == LevelLightKind.Directional && l.Script == NightCycleScript )
			{
				var k = NightCycleSunTint( hour );
				color = Scale( Linear( new GdColor( k, k, 1, 1 ) ), l.Energy );
			}
			else if ( l.Script == StrobeScript )
			{
				// strobe.gd: five ticks in six a negative white light of energy 5, the sixth a green flash (left to a
				// real-time light). Baked as the darkening, averaged over the cycle.
				color = new GdVector3( 5 * 5f / 6, 5 * 5f / 6, 5 * 5f / 6 );
				sign = -1;
			}
			if ( color.X + color.Y + color.Z <= 0 && l.Script != StrobeScript )
				continue;
			list.Add( new Light
			{
				Kind = l.Kind switch { LevelLightKind.Directional => Kind.Sun, LevelLightKind.Spot => Kind.Spot, _ => Kind.Omni },
				Position = S( l.Transform.Origin ),
				Direction = Normalize( S( l.Direction ) ),
				Color = Scale( color, sign ),
				Range = MathF.Max( l.Range, 0.01f ),
				Cutoff = MathF.Cos( l.SpotAngle * MathF.PI / 180 ),
				Shadows = l.Shadows,
			} );
		}
		return list;
	}

	/// <summary>Light arriving at a point from each light (with shadows), as Godot 3's lambert and falloffs give it.</summary>
	static GdVector3 Shade( GdVector3 point, GdVector3 normal, GdVector3 ambient, List<Light> lights, Bvh bvh )
	{
		var sum = ambient;
		foreach ( var light in lights )
		{
			var contribution = Incoming( point, light, bvh, out var toLight );
			if ( contribution <= 0 )
				continue;
			var ndl = Dot( normal, toLight );
			if ( ndl <= 0 )
				continue;
			sum = Add( sum, Scale( light.Color, contribution * ndl ) );
		}
		// Negative lights can take a surface below black; Godot's output clamps it there.
		return new GdVector3( MathF.Max( sum.X, 0 ), MathF.Max( sum.Y, 0 ), MathF.Max( sum.Z, 0 ) );
	}

	/// <summary>How much of a light reaches a point (falloff, cone and shadow), and the direction to it.</summary>
	static float Incoming( GdVector3 point, Light light, Bvh bvh, out GdVector3 toLight )
	{
		if ( light.Kind == Kind.Sun )
		{
			toLight = Scale( light.Direction, -1 );
			return light.Shadows && bvh.Occluded( point, toLight, 2000 ) ? 0 : 1;
		}

		var d = Sub( light.Position, point );
		var distance = Length( d );
		toLight = distance > 1e-5f ? Scale( d, 1 / distance ) : new GdVector3( 0, 0, 1 );
		if ( distance >= light.Range )
			return 0;

		// Godot 3: pow(1 - d / range, attenuation), attenuation 1.
		var falloff = 1 - distance / light.Range;
		if ( light.Kind == Kind.Spot )
		{
			// spot_rim = (1 - cos) / (1 - cutoff); cone = 1 - spot_rim ^ spot_attenuation (1).
			var cos = MathF.Max( -Dot( toLight, light.Direction ), light.Cutoff );
			var rim = MathF.Max( 0.0001f, (1 - cos) / (1 - light.Cutoff) );
			falloff *= MathF.Max( 0, 1 - rim );
			if ( falloff <= 0 )
				return 0;
		}

		return light.Shadows && bvh.Occluded( point, toLight, distance - RayOffset ) ? 0 : falloff;
	}

	// ------------------------------------------------------------------ probes

	static readonly GdVector3[] Faces = [new( 1, 0, 0 ), new( 0, 1, 0 ), new( 0, 0, 1 ), new( -1, 0, 0 ), new( 0, -1, 0 ), new( 0, 0, -1 )];

	static float[] BakeProbes( IReadOnlyList<PropPart> parts, GdVector3 ambient, List<Light> lights, Bvh bvh,
		out GdVector3 min, out GdVector3 max, out int nx, out int ny, out int nz )
	{
		float x0 = float.MaxValue, y0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue, z1 = float.MinValue;
		foreach ( var part in parts )
			foreach ( var gp in part.Positions )
			{
				var p = S( gp );
				x0 = MathF.Min( x0, p.X ); y0 = MathF.Min( y0, p.Y ); z0 = MathF.Min( z0, p.Z );
				x1 = MathF.Max( x1, p.X ); y1 = MathF.Max( y1, p.Y ); z1 = MathF.Max( z1, p.Z );
			}
		if ( x0 > x1 )
		{
			x0 = y0 = z0 = -1; x1 = y1 = z1 = 1;
		}
		min = new GdVector3( x0 - 1, y0 - 1, z0 - 1 );
		max = new GdVector3( x1 + 1, y1 + 1, z1 + 3 );
		var size = Sub( max, min );

		var spacing = ProbeSpacing;
		while ( true )
		{
			nx = Math.Clamp( (int)MathF.Ceiling( size.X / spacing ), 1, 256 );
			ny = Math.Clamp( (int)MathF.Ceiling( size.Y / spacing ), 1, 256 );
			nz = Math.Clamp( (int)MathF.Ceiling( size.Z / spacing ), 1, 256 );
			if ( (long)nx * ny * nz <= MaxProbes )
				break;
			spacing *= 1.15f;
		}

		var count = nx * ny * nz;
		var probes = new float[count * 18];
		var valid = new bool[count];
		var step = new GdVector3( size.X / nx, size.Y / ny, size.Z / nz );
		int gx = nx, gy = ny;
		var origin = min;

		ParallelFor( 0, count, i =>
		{
			var x = i % gx;
			var y = i / gx % gy;
			var z = i / (gx * gy);
			var point = new GdVector3( origin.X + step.X * (x + 0.5f), origin.Y + step.Y * (y + 0.5f), origin.Z + step.Z * (z + 0.5f) );

			// Inside a wall: most of the six axis rays meet the back of a surface.
			var backs = 0;
			foreach ( var f in Faces )
				if ( bvh.Hit( point, f, 64, out var back ) && back )
					backs++;
			if ( backs >= 3 )
				return;
			valid[i] = true;

			var faces = new GdVector3[6];
			for ( var f = 0; f < 6; f++ ) faces[f] = ambient;
			foreach ( var light in lights )
			{
				var amount = Incoming( point, light, bvh, out var toLight );
				if ( amount <= 0 )
					continue;
				for ( var f = 0; f < 6; f++ )
				{
					var ndl = Dot( Faces[f], toLight );
					if ( ndl > 0 )
						faces[f] = Add( faces[f], Scale( light.Color, amount * ndl ) );
				}
			}
			for ( var f = 0; f < 6; f++ )
			{
				probes[i * 18 + f * 3] = MathF.Max( faces[f].X, 0 );
				probes[i * 18 + f * 3 + 1] = MathF.Max( faces[f].Y, 0 );
				probes[i * 18 + f * 3 + 2] = MathF.Max( faces[f].Z, 0 );
			}
		} );

		// Probes buried in walls take their open neighbours' light, so models beside walls aren't darkened.
		for ( var pass = 0; pass < 6; pass++ )
		{
			var filled = valid.ToArray();
			var any = false;
			for ( var i = 0; i < count; i++ )
			{
				if ( valid[i] )
					continue;
				int x = i % nx, y = i / nx % ny, z = i / (nx * ny), n = 0;
				var acc = new float[18];
				for ( var dz = -1; dz <= 1; dz++ )
					for ( var dy = -1; dy <= 1; dy++ )
						for ( var dx = -1; dx <= 1; dx++ )
						{
							int ax = x + dx, ay = y + dy, az = z + dz;
							if ( ax < 0 || ay < 0 || az < 0 || ax >= nx || ay >= ny || az >= nz )
								continue;
							var j = ax + nx * (ay + ny * az);
							if ( !valid[j] )
								continue;
							for ( var k = 0; k < 18; k++ ) acc[k] += probes[j * 18 + k];
							n++;
						}
				if ( n == 0 )
					continue;
				for ( var k = 0; k < 18; k++ ) probes[i * 18 + k] = acc[k] / n;
				filled[i] = true;
				any = true;
			}
			valid = filled;
			if ( !any )
				break;
		}
		for ( var i = 0; i < count; i++ )
		{
			if ( valid[i] )
				continue;
			for ( var f = 0; f < 6; f++ )
			{
				probes[i * 18 + f * 3] = ambient.X;
				probes[i * 18 + f * 3 + 1] = ambient.Y;
				probes[i * 18 + f * 3 + 2] = ambient.Z;
			}
		}

		return probes;
	}

	// ------------------------------------------------------------------ charts

	sealed class Chart
	{
		public PropPart Part;
		public List<int> Triangles = [];
		public GdVector3 Normal, AxisU, AxisV;
		public float PlaneD;
		public float[] Tri2D;          // u0 v0 u1 v1 u2 v2 per triangle
		public float Luxel;
		public int MinU, MinV, W, H;    // W/H include a one-luxel border on each side
		public int Page, X, Y;

		public (float U, float V) Project( GdVector3 p ) => (Dot( p, AxisU ), Dot( p, AxisV ));

		public GdVector3 PointOnPlane( float u, float v ) =>
			Add( Add( Scale( Normal, PlaneD ), Scale( AxisU, u ) ), Scale( AxisV, v ) );

		public void Prepare()
		{
			var p = Part.Positions;
			Tri2D = new float[Triangles.Count * 6];
			for ( var i = 0; i < Triangles.Count; i++ )
				for ( var k = 0; k < 3; k++ )
				{
					var (u, v) = Project( S( p[Part.Indices[Triangles[i] * 3 + k]] ) );
					Tri2D[i * 6 + k * 2] = u;
					Tri2D[i * 6 + k * 2 + 1] = v;
				}
		}

		public void Measure( float baseLuxel )
		{
			float u0 = float.MaxValue, v0 = float.MaxValue, u1 = float.MinValue, v1 = float.MinValue;
			for ( var i = 0; i < Tri2D.Length; i += 2 )
			{
				u0 = MathF.Min( u0, Tri2D[i] ); u1 = MathF.Max( u1, Tri2D[i] );
				v0 = MathF.Min( v0, Tri2D[i + 1] ); v1 = MathF.Max( v1, Tri2D[i + 1] );
			}
			Luxel = baseLuxel;
			while ( true )
			{
				MinU = (int)MathF.Floor( u0 / Luxel );
				MinV = (int)MathF.Floor( v0 / Luxel );
				W = (int)MathF.Ceiling( u1 / Luxel ) - MinU + 3;
				H = (int)MathF.Ceiling( v1 / Luxel ) - MinV + 3;
				if ( W <= PageSize && H <= PageSize )
					break;
				Luxel *= 1.5f;
			}
		}

		/// <summary>Moves (u, v) onto the nearest of the chart's triangles; true if it was already on one.</summary>
		public bool Closest( ref float u, ref float v )
		{
			var best = float.MaxValue;
			float bu = u, bv = v;
			for ( var i = 0; i < Tri2D.Length; i += 6 )
			{
				var (cu, cv) = ClosestOnTriangle( u, v, Tri2D[i], Tri2D[i + 1], Tri2D[i + 2], Tri2D[i + 3], Tri2D[i + 4], Tri2D[i + 5] );
				var d = (cu - u) * (cu - u) + (cv - v) * (cv - v);
				if ( d < best )
				{
					best = d; bu = cu; bv = cv;
					if ( d <= 1e-10f )
						return true;
				}
			}

			// Nudge points pulled onto an edge a little inside, away from the wall the edge often meets.
			var du = bu - u;
			var dv = bv - v;
			var len = MathF.Sqrt( du * du + dv * dv );
			if ( len > 1e-6f )
			{
				bu += du / len * RayOffset;
				bv += dv / len * RayOffset;
			}
			u = bu; v = bv;
			return false;
		}
	}

	static (float, float) ClosestOnTriangle( float pu, float pv, float au, float av, float bu, float bv, float cu, float cv )
	{
		// Ericson, Real-Time Collision Detection 5.1.5, in 2D.
		float abu = bu - au, abv = bv - av, acu = cu - au, acv = cv - av, apu = pu - au, apv = pv - av;
		float d1 = abu * apu + abv * apv, d2 = acu * apu + acv * apv;
		if ( d1 <= 0 && d2 <= 0 ) return (au, av);
		float bpu = pu - bu, bpv = pv - bv;
		float d3 = abu * bpu + abv * bpv, d4 = acu * bpu + acv * bpv;
		if ( d3 >= 0 && d4 <= d3 ) return (bu, bv);
		float vc = d1 * d4 - d3 * d2;
		if ( vc <= 0 && d1 >= 0 && d3 <= 0 ) { var t = d1 / (d1 - d3); return (au + t * abu, av + t * abv); }
		float cpu = pu - cu, cpv = pv - cv;
		float d5 = abu * cpu + abv * cpv, d6 = acu * cpu + acv * cpv;
		if ( d6 >= 0 && d5 <= d6 ) return (cu, cv);
		float vb = d5 * d2 - d1 * d6;
		if ( vb <= 0 && d2 >= 0 && d6 <= 0 ) { var t = d2 / (d2 - d6); return (au + t * acu, av + t * acv); }
		float va = d3 * d6 - d5 * d4;
		if ( va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0 ) { var t = (d4 - d3) / ((d4 - d3) + (d5 - d6)); return (bu + t * (cu - bu), bv + t * (cv - bv)); }
		float denom = 1 / (va + vb + vc);
		float w1 = vb * denom, w2 = vc * denom;
		return (au + abu * w1 + acu * w2, av + abv * w1 + acv * w2);
	}

	static void BuildCharts( PropPart part, List<Chart> charts )
	{
		var p = part.Positions;
		var triCount = part.Indices.Length / 3;
		var normals = new GdVector3[triCount];
		var keys = new (int, int, int, int)[triCount];

		for ( var t = 0; t < triCount; t++ )
		{
			int ia = part.Indices[t * 3], ib = part.Indices[t * 3 + 1], ic = part.Indices[t * 3 + 2];
			var a = S( p[ia] ); var b = S( p[ib] ); var c = S( p[ic] );
			// Godot fronts are clockwise.
			var n = Cross( Sub( c, a ), Sub( b, a ) );
			if ( part.Normals is { } vn )
			{
				var avg = Add( Add( S( vn[ia] ), S( vn[ib] ) ), S( vn[ic] ) );
				if ( Dot( n, avg ) < 0 ) n = Scale( n, -1 );
			}
			n = Normalize( n );
			normals[t] = n;
			var d = Dot( n, a );
			keys[t] = ((int)MathF.Round( n.X * 200 ), (int)MathF.Round( n.Y * 200 ), (int)MathF.Round( n.Z * 200 ), (int)MathF.Round( d * 50 ));
		}

		// Union triangles of the same plane that share a corner.
		var parent = new int[triCount];
		for ( var i = 0; i < triCount; i++ ) parent[i] = i;
		int Find( int i ) { while ( parent[i] != i ) i = parent[i] = parent[parent[i]]; return i; }
		var corner = new Dictionary<((int, int, int, int), (long, long, long)), int>();
		for ( var t = 0; t < triCount; t++ )
		{
			for ( var k = 0; k < 3; k++ )
			{
				var v = p[part.Indices[t * 3 + k]];
				var key = (keys[t], ((long)MathF.Round( v.X * 1000 ), (long)MathF.Round( v.Y * 1000 ), (long)MathF.Round( v.Z * 1000 )));
				if ( corner.TryGetValue( key, out var other ) )
					parent[Find( t )] = Find( other );
				else
					corner[key] = t;
			}
		}

		var groups = new Dictionary<int, Chart>();
		for ( var t = 0; t < triCount; t++ )
		{
			if ( float.IsNaN( normals[t].X ) )
				continue;
			var root = Find( t );
			if ( !groups.TryGetValue( root, out var chart ) )
			{
				var n = normals[root];
				if ( float.IsNaN( n.X ) ) n = normals[t];
				var helper = MathF.Abs( n.Z ) < 0.9f ? new GdVector3( 0, 0, 1 ) : new GdVector3( 1, 0, 0 );
				var axisU = Normalize( Cross( helper, n ) );
				var axisV = Cross( n, axisU );
				chart = new Chart
				{
					Part = part,
					Normal = n,
					AxisU = axisU,
					AxisV = axisV,
					PlaneD = Dot( n, S( p[part.Indices[t * 3]] ) ),
				};
				groups[root] = chart;
			}
			chart.Triangles.Add( t );
		}

		foreach ( var chart in groups.Values )
		{
			chart.Prepare();
			charts.Add( chart );
		}
	}

	/// <summary>Shelf-packs charts into pages, keeping each part on one page. Returns each page's used height.</summary>
	static List<int> Pack( List<Chart> charts )
	{
		var pages = new List<int>();
		var parts = charts.GroupBy( c => c.Part ).Select( g => g.OrderByDescending( c => c.H ).ToList() )
			.OrderByDescending( g => g.Sum( c => (long)c.W * c.H ) ).ToList();

		// Shelves per page: (y, height, x used).
		var shelves = new List<List<(int Y, int H, int X)>>();
		var tops = new List<int>();

		bool TryPlace( int page, Chart chart, bool commit )
		{
			var list = shelves[page];
			for ( var s = 0; s < list.Count; s++ )
			{
				var shelf = list[s];
				if ( chart.H <= shelf.H && shelf.X + chart.W <= PageSize )
				{
					if ( commit )
					{
						chart.Page = page; chart.X = shelf.X; chart.Y = shelf.Y;
						list[s] = (shelf.Y, shelf.H, shelf.X + chart.W);
					}
					return true;
				}
			}
			if ( tops[page] + chart.H <= PageSize && chart.W <= PageSize )
			{
				if ( commit )
				{
					chart.Page = page; chart.X = 0; chart.Y = tops[page];
					list.Add( (tops[page], chart.H, chart.W) );
					tops[page] += chart.H;
				}
				return true;
			}
			return false;
		}

		foreach ( var group in parts )
		{
			var placed = false;
			for ( var page = 0; page < shelves.Count && !placed; page++ )
			{
				// Try the whole part on this page; undo if it doesn't fit.
				var savedShelves = shelves[page].ToList();
				var savedTop = tops[page];
				var ok = true;
				foreach ( var chart in group )
					if ( !TryPlace( page, chart, true ) ) { ok = false; break; }
				if ( ok ) { placed = true; break; }
				shelves[page] = savedShelves;
				tops[page] = savedTop;
			}
			if ( placed )
				continue;

			shelves.Add( [] );
			tops.Add( 0 );
			var fresh = shelves.Count - 1;
			foreach ( var chart in group )
			{
				if ( TryPlace( fresh, chart, true ) )
					continue;
				// A part too big for one page: spill onto further pages (its charts then sit on several).
				shelves.Add( [] );
				tops.Add( 0 );
				fresh = shelves.Count - 1;
				TryPlace( fresh, chart, true );
			}
		}

		pages.AddRange( tops );
		return pages;
	}

	// ------------------------------------------------------------------ BVH

	sealed class Bvh
	{
		readonly float[] _v;          // 9 floats per triangle
		readonly int[] _order;
		readonly float[] _box;        // 6 per node
		readonly int[] _node;         // per node: left child or -(first+1), count
		int _nodes;

		public int TriangleCount => _v.Length / 9;

		public Bvh( float[] vertices )
		{
			_v = vertices;
			var n = TriangleCount;
			_order = new int[n];
			var centroid = new float[n * 3];
			for ( var i = 0; i < n; i++ )
			{
				_order[i] = i;
				for ( var a = 0; a < 3; a++ )
					centroid[i * 3 + a] = (_v[i * 9 + a] + _v[i * 9 + 3 + a] + _v[i * 9 + 6 + a]) / 3;
			}
			var capacity = Math.Max( 1, n * 2 );
			_box = new float[capacity * 6];
			_node = new int[capacity * 2];
			_nodes = 1;
			if ( n > 0 )
				Build( 0, 0, n, centroid );
			else
			{
				_node[0] = -1; _node[1] = 0;
			}
		}

		void Build( int node, int first, int count, float[] centroid )
		{
			float x0 = float.MaxValue, y0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue, z1 = float.MinValue;
			float cx0 = float.MaxValue, cy0 = float.MaxValue, cz0 = float.MaxValue, cx1 = float.MinValue, cy1 = float.MinValue, cz1 = float.MinValue;
			for ( var i = first; i < first + count; i++ )
			{
				var t = _order[i] * 9;
				for ( var k = 0; k < 9; k += 3 )
				{
					x0 = MathF.Min( x0, _v[t + k] ); x1 = MathF.Max( x1, _v[t + k] );
					y0 = MathF.Min( y0, _v[t + k + 1] ); y1 = MathF.Max( y1, _v[t + k + 1] );
					z0 = MathF.Min( z0, _v[t + k + 2] ); z1 = MathF.Max( z1, _v[t + k + 2] );
				}
				var c = _order[i] * 3;
				cx0 = MathF.Min( cx0, centroid[c] ); cx1 = MathF.Max( cx1, centroid[c] );
				cy0 = MathF.Min( cy0, centroid[c + 1] ); cy1 = MathF.Max( cy1, centroid[c + 1] );
				cz0 = MathF.Min( cz0, centroid[c + 2] ); cz1 = MathF.Max( cz1, centroid[c + 2] );
			}
			var b = node * 6;
			_box[b] = x0; _box[b + 1] = y0; _box[b + 2] = z0; _box[b + 3] = x1; _box[b + 4] = y1; _box[b + 5] = z1;

			if ( count <= 4 )
			{
				_node[node * 2] = -(first + 1);
				_node[node * 2 + 1] = count;
				return;
			}

			var ex = cx1 - cx0; var ey = cy1 - cy0; var ez = cz1 - cz0;
			var axis = ex >= ey && ex >= ez ? 0 : ey >= ez ? 1 : 2;
			var mid = axis == 0 ? (cx0 + cx1) / 2 : axis == 1 ? (cy0 + cy1) / 2 : (cz0 + cz1) / 2;

			// Partition about the middle of the centroids; fall back to an even split.
			int i0 = first, i1 = first + count - 1;
			while ( i0 <= i1 )
			{
				if ( centroid[_order[i0] * 3 + axis] < mid ) i0++;
				else { (_order[i0], _order[i1]) = (_order[i1], _order[i0]); i1--; }
			}
			var leftCount = i0 - first;
			if ( leftCount == 0 || leftCount == count )
			{
				leftCount = count / 2;
				Array.Sort( _order, first, count, Comparer<int>.Create( ( p, q ) => centroid[p * 3 + axis].CompareTo( centroid[q * 3 + axis] ) ) );
			}

			var left = _nodes;
			_nodes += 2;
			_node[node * 2] = left;
			_node[node * 2 + 1] = 0;
			Build( left, first, leftCount, centroid );
			Build( left + 1, first + leftCount, count - leftCount, centroid );
		}

		public bool Occluded( GdVector3 o, GdVector3 d, float maxT ) => Trace( o, d, maxT, true, out _, out _ );

		public bool Hit( GdVector3 o, GdVector3 d, float maxT, out bool back )
		{
			var hit = Trace( o, d, maxT, false, out _, out var tri );
			back = false;
			if ( hit )
			{
				var t = tri * 9;
				var e1 = new GdVector3( _v[t + 3] - _v[t], _v[t + 4] - _v[t + 1], _v[t + 5] - _v[t + 2] );
				var e2 = new GdVector3( _v[t + 6] - _v[t], _v[t + 7] - _v[t + 1], _v[t + 8] - _v[t + 2] );
				// Godot (clockwise) fronts: the front normal is e2 x e1.
				back = Dot( Cross( e2, e1 ), d ) > 0;
			}
			return hit;
		}

		bool Trace( GdVector3 o, GdVector3 d, float maxT, bool any, out float bestT, out int bestTri )
		{
			bestT = maxT;
			bestTri = -1;
			if ( TriangleCount == 0 )
				return false;
			float ix = 1 / (MathF.Abs( d.X ) > 1e-12f ? d.X : 1e-12f), iy = 1 / (MathF.Abs( d.Y ) > 1e-12f ? d.Y : 1e-12f), iz = 1 / (MathF.Abs( d.Z ) > 1e-12f ? d.Z : 1e-12f);
			Span<int> stack = stackalloc int[96];
			var sp = 0;
			stack[sp++] = 0;
			while ( sp > 0 )
			{
				var node = stack[--sp];
				var b = node * 6;
				float tx0 = (_box[b] - o.X) * ix, tx1 = (_box[b + 3] - o.X) * ix;
				float ty0 = (_box[b + 1] - o.Y) * iy, ty1 = (_box[b + 4] - o.Y) * iy;
				float tz0 = (_box[b + 2] - o.Z) * iz, tz1 = (_box[b + 5] - o.Z) * iz;
				var tmin = MathF.Max( MathF.Max( MathF.Min( tx0, tx1 ), MathF.Min( ty0, ty1 ) ), MathF.Max( MathF.Min( tz0, tz1 ), 0 ) );
				var tmax = MathF.Min( MathF.Min( MathF.Max( tx0, tx1 ), MathF.Max( ty0, ty1 ) ), MathF.Min( MathF.Max( tz0, tz1 ), bestT ) );
				if ( tmin > tmax )
					continue;

				var child = _node[node * 2];
				if ( child >= 0 )
				{
					if ( sp + 2 > stack.Length ) continue;
					stack[sp++] = child;
					stack[sp++] = child + 1;
					continue;
				}

				var first = -child - 1;
				var count = _node[node * 2 + 1];
				for ( var i = first; i < first + count; i++ )
				{
					var tri = _order[i];
					var t = tri * 9;
					// Möller-Trumbore, both sides.
					float e1x = _v[t + 3] - _v[t], e1y = _v[t + 4] - _v[t + 1], e1z = _v[t + 5] - _v[t + 2];
					float e2x = _v[t + 6] - _v[t], e2y = _v[t + 7] - _v[t + 1], e2z = _v[t + 8] - _v[t + 2];
					float px = d.Y * e2z - d.Z * e2y, py = d.Z * e2x - d.X * e2z, pz = d.X * e2y - d.Y * e2x;
					var det = e1x * px + e1y * py + e1z * pz;
					if ( MathF.Abs( det ) < 1e-12f ) continue;
					var inv = 1 / det;
					float sx = o.X - _v[t], sy = o.Y - _v[t + 1], sz = o.Z - _v[t + 2];
					var u = (sx * px + sy * py + sz * pz) * inv;
					if ( u < 0 || u > 1 ) continue;
					float qx = sy * e1z - sz * e1y, qy = sz * e1x - sx * e1z, qz = sx * e1y - sy * e1x;
					var v = (d.X * qx + d.Y * qy + d.Z * qz) * inv;
					if ( v < 0 || u + v > 1 ) continue;
					var hitT = (e2x * qx + e2y * qy + e2z * qz) * inv;
					if ( hitT <= 0.001f || hitT >= bestT ) continue;
					bestT = hitT;
					bestTri = tri;
					if ( any ) return true;
				}
			}
			return bestTri >= 0;
		}
	}

	// ------------------------------------------------------------------ maths

	/// <summary>Godot space to s&box axes, in metres.</summary>
	static GdVector3 S( GdVector3 v ) => new( -v.Z, -v.X, v.Y );

	static GdVector3 Linear( GdColor c ) => new( ToLinear( c.R ), ToLinear( c.G ), ToLinear( c.B ) );
	static float ToLinear( float c ) => c <= 0.04045f ? c / 12.92f : MathF.Pow( (c + 0.055f) / 1.055f, 2.4f );

	static GdVector3 Add( GdVector3 a, GdVector3 b ) => new( a.X + b.X, a.Y + b.Y, a.Z + b.Z );
	static GdVector3 Sub( GdVector3 a, GdVector3 b ) => new( a.X - b.X, a.Y - b.Y, a.Z - b.Z );
	static GdVector3 Scale( GdVector3 a, float s ) => new( a.X * s, a.Y * s, a.Z * s );
	static float Dot( GdVector3 a, GdVector3 b ) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
	static float Length( GdVector3 a ) => MathF.Sqrt( Dot( a, a ) );
	static GdVector3 Cross( GdVector3 a, GdVector3 b ) => new( a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X );
	static GdVector3 Normalize( GdVector3 a )
	{
		var l = Length( a );
		return l > 1e-12f ? Scale( a, 1 / l ) : new GdVector3( float.NaN, float.NaN, float.NaN );
	}
}
