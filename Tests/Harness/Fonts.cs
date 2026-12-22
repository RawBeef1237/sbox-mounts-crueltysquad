using System;
using System.IO;
using System.Diagnostics;
using CrueltySquad.Godot;

/// <summary>Draws a line of text from a .ttf to a PNG: Harness --font font.ttf out.png "text" size spacing scale [padding].</summary>
static class Fonts
{
	public static void Run( string[] args )
	{
		var timer = Stopwatch.StartNew();
		using var file = File.OpenRead( args[0] );
		long bytes = 0;
		var font = new TrueTypeFont( ( offset, length ) =>
		{
			var data = new byte[length];
			file.Position = offset;
			file.ReadExactly( data );
			bytes += length;
			return data;
		} );
		var line = font.Draw( args[2], int.Parse( args[3] ), int.Parse( args[4] ), int.Parse( args[5] ), args.Length > 6 ? int.Parse( args[6] ) : 0 );
		Console.WriteLine( $"{args[2]}: {line.Width}x{line.Height}, {bytes / 1024} KB read, {timer.ElapsedMilliseconds} ms" );
		var rgba = new byte[line.Coverage.Length * 4];
		for ( var i = 0; i < line.Coverage.Length; i++ )
		{
			rgba[i * 4 + 1] = line.Coverage[i];
			rgba[i * 4 + 3] = 255;
		}
		File.WriteAllBytes( args[1], PngFile.Encode( line.Width, line.Height, rgba ) );
	}
}
