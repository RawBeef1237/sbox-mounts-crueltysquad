using System;

namespace CrueltySquad.Godot;

public static class GodotPath
{
	/// <summary>
	/// Turns a Godot resource path (<c>res://Maps/foo.png</c>) into the form used by this mount (<c>Maps/foo.png</c>).
	/// </summary>
	public static string Normalize( string path )
	{
		if ( string.IsNullOrEmpty( path ) )
			return path;

		path = path.Replace( '\\', '/' );

		if ( path.StartsWith( "res://", StringComparison.OrdinalIgnoreCase ) )
			path = path[6..];

		return path.TrimStart( '/' );
	}

	/// <summary>Lower-case extension without the dot, e.g. <c>png</c>.</summary>
	public static string Extension( string path )
	{
		var slash = path.LastIndexOf( '/' );
		var dot = path.LastIndexOf( '.' );
		return dot > slash ? path[(dot + 1)..].ToLowerInvariant() : "";
	}
}
