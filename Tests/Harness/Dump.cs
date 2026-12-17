using System;
using System.Text;
using CrueltySquad.Godot;

/// <summary>Prints the structure of Godot binary resources in the pack, for working out formats.</summary>
static class Dump
{
	public static void Run( PckArchive pack, GodotCatalog catalog, IEnumerable<string> patterns )
	{
		foreach ( var pattern in patterns )
		{
			var matches = pack.Entries.Where( e => Like( e.Path, pattern ) || Like( catalog.Resolve( e.Path ), pattern ) ).Take( 3 ).ToList();
			if ( matches.Count == 0 ) Console.WriteLine( $"(nothing matches {pattern})" );

			foreach ( var entry in matches )
			{
				Console.WriteLine( $"===== {entry.Path} ({entry.Size} bytes)" );
				var data = pack.Read( entry );
				if ( !BinaryResource.IsBinaryResource( data ) )
				{
					Console.WriteLine( Encoding.UTF8.GetString( data, 0, Math.Min( data.Length, 1500 ) ) );
					continue;
				}

				try
				{
					var res = BinaryResource.Read( data );
					Console.WriteLine( $"main {res.MainType}; external: {string.Join( ", ", res.External.Select( e => $"{e.Type} {e.Path}" ) )}" );
					foreach ( var r in res.Resources )
					{
						Console.WriteLine( $"-- {r}" );
						foreach ( var (k, v) in r.Properties ) Console.WriteLine( $"   {k} = {Show( v, 1 )}" );
					}
				}
				catch ( Exception e ) { Console.WriteLine( $"  failed: {e.Message}" ); }
			}
		}
	}

	static bool Like( string path, string pattern ) =>
		pattern.StartsWith( '*' ) ? path.EndsWith( pattern[1..], StringComparison.OrdinalIgnoreCase ) : path.Contains( pattern, StringComparison.OrdinalIgnoreCase );

	static string Show( object v, int depth ) => v switch
	{
		null => "null",
		string s => $"\"{(s.Length > 120 ? s[..120] + "…" : s)}\"",
		byte[] b => $"bytes[{b.Length}]",
		int[] a => $"int[{a.Length}] {string.Join( ",", a.Take( 6 ) )}",
		float[] a => $"float[{a.Length}] {string.Join( ",", a.Take( 6 ) )}",
		GdVector3[] a => $"vec3[{a.Length}] {string.Join( " ", a.Take( 2 ) )}",
		GdVector2[] a => $"vec2[{a.Length}]",
		GdColor[] a => $"color[{a.Length}]",
		string[] a => $"string[{a.Length}] {string.Join( ",", a.Take( 4 ) )}",
		List<object> l when depth < 4 => $"[{l.Count}] [" + string.Join( ", ", l.Take( 12 ).Select( x => Show( x, depth + 1 ) ) ) + "]",
		Dictionary<object, object> d when depth < 4 => "{ " + string.Join( "; ", d.Select( kv => $"{kv.Key}: {Show( kv.Value, depth + 1 )}" ) ) + " }",
		_ => v.ToString(),
	};
}
