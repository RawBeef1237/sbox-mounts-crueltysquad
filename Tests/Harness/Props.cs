using System;
using System.IO.Compression;
using CrueltySquad.Godot;

/// <summary>Checks text resources and prop assembly, and renders the props for a visual check.</summary>
static class Props
{
	public static void Run( PckArchive pack, GodotCatalog catalog, string outDir, List<string> failures )
	{
		var resources = new GodotResources( pack, catalog );

		// ---- Every text resource
		int textOk = 0;
		var timer = System.Diagnostics.Stopwatch.StartNew();
		foreach ( var entry in pack.Entries.Where( e => e.Path.EndsWith( ".tscn", StringComparison.OrdinalIgnoreCase ) || e.Path.EndsWith( ".tres", StringComparison.OrdinalIgnoreCase ) ) )
		{
			try
			{
				TextResource.Parse( pack.ReadText( entry.Path ) );
				textOk++;
			}
			catch ( Exception e ) { failures.Add( $"text {entry.Path}: {e.Message}" ); }
		}
		Console.WriteLine( $"Text resources: {textOk} parsed ({timer.ElapsedMilliseconds} ms)" );

		// ---- Every ArrayMesh, binary or embedded in text scenes
		int meshes = 0, surfaces = 0;
		foreach ( var asset in catalog.Assets.Where( a => a.Kind == GodotAssetKind.Mesh ) )
		{
			try
			{
				var s = GodotMesh.Read( resources.Load( asset.Name )?.Main );
				meshes++;
				surfaces += s.Count;
				foreach ( var surface in s ) CheckSurface( surface, asset.Name, failures );
			}
			catch ( Exception e ) { failures.Add( $"mesh {asset.Name}: {e.Message}" ); }
		}
		Console.WriteLine( $"Imported meshes: {meshes} decoded, {surfaces} surfaces" );

		// ---- Props
		var props = PropScenes.Find( pack );
		Console.WriteLine( $"Prop scenes: {props.Count}" );

		var warnings = new Dictionary<string, int>();
		var renders = new List<(string Name, byte[] Rgba)>();
		int textured = 0, untextured = 0, missingTexture = 0, empty = 0;
		var colliderKinds = new Dictionary<PropColliderKind, int>();
		var textureCache = new Dictionary<string, (int W, int H, byte[] Rgba)>();

		foreach ( var scene in props )
		{
			try
			{
				var geometry = PropAssembler.Assemble( resources, scene );

				foreach ( var w in geometry.Warnings )
				{
					var key = System.Text.RegularExpressions.Regex.Replace( w, @"^[^:]*: ", "" );
					key = System.Text.RegularExpressions.Regex.Replace( key, @"[\w/]+\.(tscn|scn|obj|tres)", "<file>" );
					warnings[key] = warnings.GetValueOrDefault( key ) + 1;
				}

				if ( geometry.Parts.Count == 0 ) { empty++; continue; }

				foreach ( var part in geometry.Parts )
				{
					if ( part.Indices.Any( i => i < 0 || i >= part.Positions.Length ) )
						failures.Add( $"prop {scene}: index out of range in {part.Source}" );

					if ( part.Material.AlbedoTexture is { } tex )
					{
						if ( catalog.Find( tex ) is null ) { missingTexture++; failures.Add( $"prop {scene}: texture {tex} not in pack" ); }
						else textured++;
					}
					else untextured++;
				}

				foreach ( var c in geometry.Colliders ) colliderKinds[c.Kind] = colliderKinds.GetValueOrDefault( c.Kind ) + 1;

				renders.Add( (Path.GetFileNameWithoutExtension( scene ), Render( geometry, pack, catalog, textureCache )) );
			}
			catch ( Exception e ) { failures.Add( $"prop {scene}: {e.GetType().Name}: {e.Message}" ); }
		}

		Console.WriteLine( $"  parts: {textured} textured, {untextured} untextured (colour only), {missingTexture} missing textures; {empty} scenes with no visible mesh" );
		Console.WriteLine( $"  colliders: {string.Join( ", ", colliderKinds.Select( kv => $"{kv.Value} {kv.Key}" ) )}" );
		foreach ( var (w, n) in warnings.OrderByDescending( kv => kv.Value ) ) Console.WriteLine( $"  warning x{n}: {w}" );

		if ( renders.Count > 0 )
		{
			const int cols = 10;
			var rows = (renders.Count + cols - 1) / cols;
			var sheet = new byte[cols * Cell * rows * Cell * 4];
			for ( var i = 0; i < renders.Count; i++ )
			{
				var ox = i % cols * Cell; var oy = i / cols * Cell;
				for ( var y = 0; y < Cell; y++ )
					Array.Copy( renders[i].Rgba, y * Cell * 4, sheet, ((oy + y) * cols * Cell + ox) * 4, Cell * 4 );
			}
			File.WriteAllBytes( Path.Combine( outDir, "props_sheet.png" ), PngFile.Encode( cols * Cell, rows * Cell, sheet ) );
			File.WriteAllLines( Path.Combine( outDir, "props_sheet.txt" ), renders.Select( ( r, i ) => $"{i,3} (row {i / cols}, col {i % cols}) {r.Name}" ) );
		}
	}

	static void CheckSurface( MeshSurface s, string name, List<string> failures )
	{
		if ( s.Indices.Any( i => i < 0 || i >= s.Positions.Length ) ) failures.Add( $"mesh {name}: index out of range" );
		if ( s.Normals is not null && s.Normals.Any( n => float.IsNaN( n.X ) ) ) failures.Add( $"mesh {name}: NaN normal" );
	}

	const int Cell = 128;

	/// <summary>
	/// Orthographic render in s&box space, seen from the front-left and slightly above
	/// (camera looks along +X and -Z, so the prop's front, +X, faces the viewer).
	/// </summary>
	static byte[] Render( PropGeometry geometry, PckArchive pack, GodotCatalog catalog, Dictionary<string, (int W, int H, byte[] Rgba)> textures )
	{
		var rgba = new byte[Cell * Cell * 4];
		for ( var i = 0; i < Cell * Cell; i++ ) { rgba[i * 4] = 40; rgba[i * 4 + 1] = 44; rgba[i * 4 + 2] = 52; rgba[i * 4 + 3] = 255; }
		var depth = new float[Cell * Cell];
		Array.Fill( depth, float.MaxValue );

		// View: yaw 30 degrees from the front, pitch 20 degrees down.
		var yaw = 30f * MathF.PI / 180; var pitch = 20f * MathF.PI / 180;
		(float sx, float sy, float d) View( (float X, float Y, float Z) p )
		{
			// Rotate around Z by yaw, then tilt.
			var x = p.X * MathF.Cos( yaw ) - p.Y * MathF.Sin( yaw );
			var y = p.X * MathF.Sin( yaw ) + p.Y * MathF.Cos( yaw );
			var z = p.Z;
			// Camera at +X looking towards -X: screen right = -y... use left = +Y so screen x = -y.
			var depthAlong = -x * MathF.Cos( pitch ) - z * MathF.Sin( pitch );
			var up = z * MathF.Cos( pitch ) - x * MathF.Sin( pitch );
			return (-y, up, depthAlong);
		}

		var all = geometry.Parts.SelectMany( p => p.Positions ).Select( v => View( SboxSpace.Position( v ) ) ).ToList();
		if ( all.Count == 0 ) return rgba;
		float minX = all.Min( p => p.sx ), maxX = all.Max( p => p.sx ), minY = all.Min( p => p.sy ), maxY = all.Max( p => p.sy );
		var scale = (Cell - 8) / MathF.Max( 1e-3f, MathF.Max( maxX - minX, maxY - minY ) );
		var cx = (minX + maxX) / 2; var cy = (minY + maxY) / 2;

		var light = Norm( (0.5f, 0.3f, 0.8f) );

		foreach ( var part in geometry.Parts )
		{
			var m = part.Material;
			var tex = m.AlbedoTexture is { } path ? Texture( path, pack, catalog, textures ) : default;
			var screen = part.Positions.Select( v =>
			{
				var (sx, sy, d) = View( SboxSpace.Position( v ) );
				return (x: (sx - cx) * scale + Cell / 2f, y: Cell / 2f - (sy - cy) * scale, d);
			} ).ToArray();

			for ( var t = 0; t + 2 < part.Indices.Length; t += 3 )
			{
				int i0 = part.Indices[t], i1 = part.Indices[t + 1], i2 = part.Indices[t + 2];
				var a = screen[i0]; var b = screen[i1]; var c = screen[i2];
				var area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
				if ( MathF.Abs( area ) < 1e-6f ) continue;

				var n = part.Normals is null ? (0f, 0f, 1f) : SboxSpace.Direction( part.Normals[i0] );
				var shade = 0.45f + 0.55f * MathF.Max( 0, n.Item1 * light.x + n.Item2 * light.y + n.Item3 * light.z );
				if ( m.Unshaded ) shade = 1;

				int x0 = (int)MathF.Max( 0, MathF.Floor( MathF.Min( a.x, MathF.Min( b.x, c.x ) ) ) ), x1 = (int)MathF.Min( Cell - 1, MathF.Ceiling( MathF.Max( a.x, MathF.Max( b.x, c.x ) ) ) );
				int y0 = (int)MathF.Max( 0, MathF.Floor( MathF.Min( a.y, MathF.Min( b.y, c.y ) ) ) ), y1 = (int)MathF.Min( Cell - 1, MathF.Ceiling( MathF.Max( a.y, MathF.Max( b.y, c.y ) ) ) );

				for ( var y = y0; y <= y1; y++ )
				for ( var x = x0; x <= x1; x++ )
				{
					float px = x + 0.5f, py = y + 0.5f;
					var w0 = ((b.x - px) * (c.y - py) - (b.y - py) * (c.x - px)) / area;
					var w1 = ((c.x - px) * (a.y - py) - (c.y - py) * (a.x - px)) / area;
					var w2 = 1 - w0 - w1;
					if ( w0 < 0 || w1 < 0 || w2 < 0 ) continue;

					var d = w0 * a.d + w1 * b.d + w2 * c.d;
					var di = y * Cell + x;
					if ( d >= depth[di] ) continue;

					float r = m.AlbedoColor.R, g = m.AlbedoColor.G, bl = m.AlbedoColor.B, alpha = 1;
					if ( tex.Rgba is not null && part.Uv is not null )
					{
						var u = (w0 * part.Uv[i0].X + w1 * part.Uv[i1].X + w2 * part.Uv[i2].X) * m.UvScale.X + m.UvOffset.X;
						var v = (w0 * part.Uv[i0].Y + w1 * part.Uv[i1].Y + w2 * part.Uv[i2].Y) * m.UvScale.Y + m.UvOffset.Y;
						var tx = (int)((u - MathF.Floor( u )) * tex.W) % tex.W;
						var ty = (int)((v - MathF.Floor( v )) * tex.H) % tex.H;
						var ti = (ty * tex.W + tx) * 4;
						r *= tex.Rgba[ti] / 255f; g *= tex.Rgba[ti + 1] / 255f; bl *= tex.Rgba[ti + 2] / 255f; alpha = tex.Rgba[ti + 3] / 255f;
					}
					if ( (m.AlphaScissor || m.Transparent) && alpha < 0.5f ) continue;

					depth[di] = d;
					rgba[di * 4] = (byte)Math.Clamp( r * shade * 255, 0, 255 );
					rgba[di * 4 + 1] = (byte)Math.Clamp( g * shade * 255, 0, 255 );
					rgba[di * 4 + 2] = (byte)Math.Clamp( bl * shade * 255, 0, 255 );
				}
			}
		}

		return rgba;
	}

	static (float x, float y, float z) Norm( (float x, float y, float z) v )
	{
		var l = MathF.Sqrt( v.x * v.x + v.y * v.y + v.z * v.z );
		return (v.x / l, v.y / l, v.z / l);
	}

	static (int W, int H, byte[] Rgba) Texture( string path, PckArchive pack, GodotCatalog catalog, Dictionary<string, (int W, int H, byte[] Rgba)> cache )
	{
		if ( cache.TryGetValue( path, out var cached ) ) return cached;

		(int, int, byte[]) result = default;
		try
		{
			if ( catalog.Find( path ) is { } asset )
			{
				var data = pack.Read( asset.DataPath );
				if ( asset.DataPath.EndsWith( ".stex", StringComparison.OrdinalIgnoreCase ) )
				{
					var tex = StreamTexture.Read( data );
					if ( tex.EncodedImage is { } png ) result = PngFile.Decode( png );
					else if ( tex.BlockCompressed is { } bc ) result = (tex.Width, tex.Height, BlockDecoder.Decode( tex.Format, tex.Width, tex.Height, bc ));
					else result = (tex.Width, tex.Height, tex.Rgba);
				}
				else result = PngFile.Decode( data );
			}
		}
		catch { }

		return cache[path] = result;
	}
}

/// <summary>Minimal PNG encoder/decoder for the harness (8-bit RGB/RGBA/grey/palette, non-interlaced).</summary>
static class PngFile
{
	public static byte[] Encode( int w, int h, byte[] rgba )
	{
		using var raw = new MemoryStream();
		using ( var z = new ZLibStream( raw, CompressionLevel.Fastest, true ) )
			for ( var y = 0; y < h; y++ ) { z.WriteByte( 0 ); z.Write( rgba, y * w * 4, w * 4 ); }

		using var png = new MemoryStream();
		png.Write( [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A] );
		var ihdr = new byte[13];
		System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian( ihdr, w );
		System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian( ihdr.AsSpan( 4 ), h );
		ihdr[8] = 8; ihdr[9] = 6;
		Chunk( png, "IHDR", ihdr ); Chunk( png, "IDAT", raw.ToArray() ); Chunk( png, "IEND", [] );
		return png.ToArray();
	}

	static void Chunk( Stream s, string type, byte[] data )
	{
		var b = new byte[4];
		System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian( b, data.Length ); s.Write( b );
		var td = System.Text.Encoding.ASCII.GetBytes( type ).Concat( data ).ToArray();
		s.Write( td );
		var c = 0xFFFFFFFFu;
		foreach ( var x in td ) { c ^= x; for ( var k = 0; k < 8; k++ ) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; }
		System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian( b, ~c ); s.Write( b );
	}

	public static (int W, int H, byte[] Rgba) Decode( byte[] png )
	{
		int pos = 8, w = 0, h = 0, colorType = 0, bitDepth = 8;
		byte[] palette = null, trns = null;
		using var idat = new MemoryStream();

		while ( pos + 8 <= png.Length )
		{
			var len = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian( png.AsSpan( pos ) );
			var type = System.Text.Encoding.ASCII.GetString( png, pos + 4, 4 );
			var data = png.AsSpan( pos + 8, len );
			if ( type == "IHDR" ) { w = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian( data ); h = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian( data[4..] ); bitDepth = data[8]; colorType = data[9]; }
			else if ( type == "PLTE" ) palette = data.ToArray();
			else if ( type == "tRNS" ) trns = data.ToArray();
			else if ( type == "IDAT" ) idat.Write( data );
			else if ( type == "IEND" ) break;
			pos += 12 + len;
		}

		if ( bitDepth != 8 ) throw new NotSupportedException( $"PNG bit depth {bitDepth}" );
		var channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => throw new NotSupportedException( $"PNG colour type {colorType}" ) };

		idat.Position = 0;
		using var z = new ZLibStream( idat, CompressionMode.Decompress );
		using var raw = new MemoryStream();
		z.CopyTo( raw );
		var src = raw.ToArray();

		var stride = w * channels;
		var prev = new byte[stride];
		var cur = new byte[stride];
		var rgba = new byte[w * h * 4];

		for ( var y = 0; y < h; y++ )
		{
			var filter = src[y * (stride + 1)];
			Array.Copy( src, y * (stride + 1) + 1, cur, 0, stride );
			for ( var x = 0; x < stride; x++ )
			{
				int a = x >= channels ? cur[x - channels] : 0, b = prev[x], c = x >= channels ? prev[x - channels] : 0;
				cur[x] = (byte)(cur[x] + filter switch
				{
					1 => a,
					2 => b,
					3 => (a + b) / 2,
					4 => Paeth( a, b, c ),
					_ => 0,
				});
			}

			for ( var x = 0; x < w; x++ )
			{
				var o = (y * w + x) * 4;
				switch ( colorType )
				{
					case 0: rgba[o] = rgba[o + 1] = rgba[o + 2] = cur[x]; rgba[o + 3] = 255; break;
					case 2: rgba[o] = cur[x * 3]; rgba[o + 1] = cur[x * 3 + 1]; rgba[o + 2] = cur[x * 3 + 2]; rgba[o + 3] = 255; break;
					case 3:
						var p = cur[x];
						rgba[o] = palette[p * 3]; rgba[o + 1] = palette[p * 3 + 1]; rgba[o + 2] = palette[p * 3 + 2];
						rgba[o + 3] = trns is not null && p < trns.Length ? trns[p] : (byte)255;
						break;
					case 4: rgba[o] = rgba[o + 1] = rgba[o + 2] = cur[x * 2]; rgba[o + 3] = cur[x * 2 + 1]; break;
					default: Array.Copy( cur, x * 4, rgba, o, 4 ); break;
				}
			}

			(prev, cur) = (cur, prev);
		}

		return (w, h, rgba);
	}

	static int Paeth( int a, int b, int c )
	{
		var p = a + b - c;
		int pa = Math.Abs( p - a ), pb = Math.Abs( p - b ), pc = Math.Abs( p - c );
		return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
	}
}
