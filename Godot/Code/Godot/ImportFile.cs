using System;

namespace CrueltySquad.Godot;

/// <summary>
/// The <c>[remap]</c> section of a Godot <c>.import</c> or <c>.remap</c> file: where the engine actually
/// loads a resource from once it has been imported or compiled.
/// </summary>
public sealed class ImportFile
{
	/// <summary>The original resource path this file describes, e.g. <c>Maps/textures/base/Stone4.png</c>.</summary>
	public string SourcePath { get; init; }

	/// <summary>Importer name, e.g. <c>texture</c>, <c>wav</c>, <c>ogg_vorbis</c>, <c>scene</c>, <c>wavefront_obj</c>.</summary>
	public string Importer { get; init; }

	/// <summary>Resource type the import produces, e.g. <c>StreamTexture</c>, <c>AudioStreamSample</c>, <c>PackedScene</c>.</summary>
	public string Type { get; init; }

	/// <summary>
	/// Imported data paths keyed by variant: <c>""</c> for a plain <c>path=</c>, <c>"s3tc"</c> for <c>path.s3tc=</c> and so on.
	/// </summary>
	public Dictionary<string, string> Paths { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The imported file to load: a plain path if there is one, otherwise the first variant from
	/// <paramref name="preferredVariants"/> that exists, otherwise any variant.
	/// </summary>
	public string DataPath( params string[] preferredVariants )
	{
		if ( Paths.TryGetValue( "", out var plain ) )
			return plain;

		foreach ( var variant in preferredVariants )
		{
			if ( Paths.TryGetValue( variant, out var path ) )
				return path;
		}

		return Paths.Values.FirstOrDefault();
	}

	/// <summary>
	/// Parses the <c>[remap]</c> section. <paramref name="sourcePath"/> is the path of the resource the file
	/// belongs to (the .import/.remap path without that extension).
	/// </summary>
	public static ImportFile Parse( string sourcePath, string text )
	{
		string importer = null, type = null;
		var paths = new List<(string Variant, string Path)>();
		var inRemap = false;

		foreach ( var rawLine in text.Split( '\n' ) )
		{
			var line = rawLine.Trim();
			if ( line.Length == 0 || line[0] == ';' )
				continue;

			if ( line[0] == '[' )
			{
				inRemap = line.Equals( "[remap]", StringComparison.OrdinalIgnoreCase );
				continue;
			}

			if ( !inRemap )
				continue;

			var equals = line.IndexOf( '=' );
			if ( equals <= 0 )
				continue;

			var key = line[..equals].Trim();
			var value = Unquote( line[(equals + 1)..].Trim() );

			if ( key == "importer" ) importer = value;
			else if ( key == "type" ) type = value;
			else if ( key == "path" ) paths.Add( ("", value) );
			else if ( key.StartsWith( "path.", StringComparison.Ordinal ) ) paths.Add( (key[5..], value) );
		}

		var file = new ImportFile { SourcePath = GodotPath.Normalize( sourcePath ), Importer = importer, Type = type };

		foreach ( var (variant, path) in paths )
			file.Paths[variant] = GodotPath.Normalize( path );

		return file;
	}

	static string Unquote( string value ) =>
		value.Length >= 2 && value[0] == '"' && value[^1] == '"' ? value[1..^1] : value;
}
