using System;
using System.Diagnostics;
using System.IO.Compression;
using CrueltySquad.Godot;

if ( args.Length > 1 && args[0] == "--font" ) { Fonts.Run( args[1..] ); return 0; }

// Usage: Harness <crueltysquad.pck> <output folder>
var pckPath = args[0];
var outDir = args[1];
if ( !outDir.StartsWith( "--" ) ) Directory.CreateDirectory( outDir );

var timer = Stopwatch.StartNew();
using var pack = new PckArchive( File.OpenRead( pckPath ) );
Console.WriteLine( $"Pack: format {pack.FormatVersion}, Godot {pack.EngineMajor}.{pack.EngineMinor}.{pack.EnginePatch}, {pack.Entries.Count} files, start {pack.PackStart}" );

var catalog = new GodotCatalog( pack );
if ( args.Length > 2 && args[1] == "--dump" ) { Dump.Run( pack, catalog, args[2..] ); return 0; }
if ( args.Length > 2 && args[1] == "--skinned" ) { Skinned.Run( pack, catalog, args[2..] ); return 0; }
Console.WriteLine( $"Catalog: {catalog.Assets.Count} assets, {catalog.Remaps.Count} remaps ({timer.ElapsedMilliseconds} ms)" );
foreach ( var group in catalog.Assets.GroupBy( a => a.Kind ).OrderBy( g => g.Key ) )
	Console.WriteLine( $"  {group.Key,-9} {group.Count()}" );

var failures = new List<string>();

// ---- Textures
var textureStats = new SortedDictionary<string, int>();
var sheet = new List<(string Name, int W, int H, byte[] Rgba)>();

foreach ( var asset in catalog.Assets.Where( a => a.Kind == GodotAssetKind.Texture ).OrderBy( a => a.Name ) )
{
	try
	{
		var data = pack.Read( asset.DataPath );
		if ( !asset.DataPath.EndsWith( ".stex", StringComparison.OrdinalIgnoreCase ) )
		{
			Count( textureStats, "raw image file" );
			continue;
		}

		var tex = StreamTexture.Read( data );
		string kind;

		if ( tex.EncodedImage is { } img )
		{
			var isPng = img.Length > 8 && img[0] == 0x89 && img[1] == 'P' && img[2] == 'N' && img[3] == 'G';
			var isWebp = img.Length > 12 && img[0] == 'R' && img[8] == 'W';
			if ( !isPng && !isWebp ) throw new InvalidDataException( "encoded image is neither PNG nor WebP" );
			kind = isPng ? "png" : "webp";
		}
		else if ( tex.BlockCompressed is { } bc )
		{
			if ( bc.Length != ImageLayout.ChainSize( tex.Format, tex.Width, tex.Height, tex.MipCount ) )
				throw new InvalidDataException( "block data length mismatch" );
			kind = $"{tex.Format} upload ({(tex.MipCount > 1 ? "mips" : "no mips")})";
			if ( sheet.Count < 80 && asset.Name.Contains( "textures", StringComparison.OrdinalIgnoreCase ) && sheet.Count % 1 == 0 )
				sheet.Add( (asset.Name, tex.Width, tex.Height, BlockDecoder.Decode( tex.Format, tex.Width, tex.Height, bc )) );
		}
		else
		{
			if ( tex.Rgba.Length != tex.Width * tex.Height * 4 ) throw new InvalidDataException( "rgba length mismatch" );
			kind = $"{tex.Format} -> rgba";
			if ( sheet.Count < 96 ) sheet.Add( (asset.Name, tex.Width, tex.Height, tex.Rgba) );
		}

		Count( textureStats, $"{kind}, {(tex.Filtered ? "filtered" : "point")}" );
	}
	catch ( Exception e )
	{
		failures.Add( $"texture {asset.Name}: {e.Message}" );
	}
}

Console.WriteLine( "Textures:" );
foreach ( var (k, v) in textureStats ) Console.WriteLine( $"  {v,5}  {k}" );

// ---- Sounds
var soundStats = new SortedDictionary<string, int>();
long totalBytes = 0;
var samplesWritten = 0;

foreach ( var asset in catalog.Assets.Where( a => a.Kind == GodotAssetKind.Sound ).OrderBy( a => a.Name ) )
{
	try
	{
		var data = pack.Read( asset.DataPath );
		var sound = GodotSound.Read( asset.DataPath, data );
		var d = sound.Data;

		switch ( sound.Kind )
		{
			case GodotSoundKind.Wav:
				if ( d.Length < 44 || d[0] != 'R' || d[8] != 'W' ) throw new InvalidDataException( "bad WAV" );
				var sample = BinaryResource.IsBinaryResource( data ) ? BinaryResource.Read( data ).Main : null;
				var format = sample?.GetInt( "format" ) switch { 0 => "8-bit", 1 => "16-bit", 2 => "IMA-ADPCM", _ => "raw" };
				Count( soundStats, $"wav {format} {(sound.Channels == 2 ? "stereo" : "mono")}{(sound.Loops ? " looping" : "")}" );
				if ( samplesWritten < 3 && (format == "IMA-ADPCM" || sound.Loops || samplesWritten == 0) )
				{
					File.WriteAllBytes( Path.Combine( outDir, $"sample{samplesWritten++}_{Path.GetFileNameWithoutExtension( asset.Name )}.wav" ), d );
				}
				break;
			case GodotSoundKind.Ogg:
				if ( d.Length < 4 || d[0] != 'O' || d[1] != 'g' || d[2] != 'g' || d[3] != 'S' ) throw new InvalidDataException( "bad Ogg" );
				Count( soundStats, $"ogg{(sound.Loops ? " looping" : "")}" );
				break;
			case GodotSoundKind.Mp3:
				var mp3 = d.Length > 3 && (d[0] == 'I' && d[1] == 'D' && d[2] == '3' || d[0] == 0xFF && (d[1] & 0xE0) == 0xE0);
				if ( !mp3 ) throw new InvalidDataException( "bad MP3" );
				Count( soundStats, $"mp3{(sound.Loops ? " looping" : "")}" );
				break;
		}

		totalBytes += d.Length;
	}
	catch ( Exception e )
	{
		failures.Add( $"sound {asset.Name}: {e.Message}" );
	}
}

Console.WriteLine( $"Sounds ({totalBytes / 1e6:0.0} MB decoded):" );
foreach ( var (k, v) in soundStats ) Console.WriteLine( $"  {v,5}  {k}" );

// ---- Every binary resource in the pack, to exercise the RSRC/RSCC reader ahead of meshes and materials
var resourceStats = new SortedDictionary<string, int>();
foreach ( var entry in pack.Entries )
{
	var head = pack.Read( entry, 32 );
	if ( !BinaryResource.IsBinaryResource( head ) ) continue;

	var ext = GodotPath.Extension( entry.Path );
	var compressed = head[2] == 'C';
	var label = $".{ext}{(compressed ? $" RSCC/{GodotCompression.PeekMode( head, 4 )}" : "")}";

	try
	{
		var res = BinaryResource.Read( pack.Read( entry ) );
		Count( resourceStats, $"{label} ok ({res.MainType})" );
	}
	catch ( NotSupportedException e )
	{
		Count( resourceStats, $"{label} skipped: {e.Message}" );
	}
	catch ( Exception e )
	{
		Count( resourceStats, $"{label} FAILED" );
		failures.Add( $"resource {entry.Path}: {e.Message}" );
	}
}

Console.WriteLine( "Binary resources:" );
foreach ( var (k, v) in resourceStats ) Console.WriteLine( $"  {v,5}  {k}" );

// ---- Contact sheet of decoded textures, for a visual check
if ( sheet.Count > 0 )
{
	const int cell = 96, cols = 12;
	var rows = (sheet.Count + cols - 1) / cols;
	var w = cols * cell; var h = rows * cell;
	var px = new byte[w * h * 4];
	for ( var i = 0; i < sheet.Count; i++ )
	{
		var (_, tw, th, rgba) = sheet[i];
		var ox = i % cols * cell; var oy = i / cols * cell;
		for ( var y = 0; y < cell; y++ )
		for ( var x = 0; x < cell; x++ )
		{
			var sx = x * tw / cell; var sy = y * th / cell;
			Array.Copy( rgba, (sy * tw + sx) * 4, px, ((oy + y) * w + ox + x) * 4, 4 );
			px[((oy + y) * w + ox + x) * 4 + 3] = 255;
		}
	}
	File.WriteAllBytes( Path.Combine( outDir, "texture_sheet.png" ), Png( w, h, px ) );
	File.WriteAllLines( Path.Combine( outDir, "texture_sheet.txt" ), sheet.Select( ( s, i ) => $"{i,3} {s.W}x{s.H} {s.Name}" ) );
}

Props.Run( pack, catalog, outDir, failures );
Levels.Run( pack, catalog, failures );

Console.WriteLine( $"Failures: {failures.Count}" );
foreach ( var f in failures.Take( 40 ) ) Console.WriteLine( "  " + f );
Console.WriteLine( $"Done in {timer.Elapsed.TotalSeconds:0.0}s" );
return failures.Count == 0 ? 0 : 1;

static void Count( IDictionary<string, int> d, string key ) => d[key] = d.TryGetValue( key, out var n ) ? n + 1 : 1;

static byte[] Png( int w, int h, byte[] rgba )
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

	static void Chunk( Stream s, string type, byte[] data )
	{
		var b = new byte[4];
		System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian( b, data.Length ); s.Write( b );
		var td = System.Text.Encoding.ASCII.GetBytes( type ).Concat( data ).ToArray();
		s.Write( td );
		System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian( b, Crc( td ) ); s.Write( b );
	}

	static uint Crc( byte[] d )
	{
		var c = 0xFFFFFFFFu;
		foreach ( var x in d ) { c ^= x; for ( var k = 0; k < 8; k++ ) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; }
		return ~c;
	}
}
