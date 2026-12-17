using System;

namespace CrueltySquad.Godot;

public enum GodotAssetKind
{
	Texture,
	Sound,
	Scene,
	Mesh,
	Material,
	Other,
}

/// <summary>
/// One resource as the game sees it: <see cref="Name"/> is its original path (<c>Maps/textures/base/Stone4.png</c>),
/// <see cref="DataPath"/> is the file in the pack that actually holds it (often under <c>.import/</c>).
/// </summary>
public sealed record GodotAsset( GodotAssetKind Kind, string Name, string DataPath, ImportFile Import );

/// <summary>
/// Works out what's in a pack: follows .import and .remap files back to the resource paths the game uses,
/// so assets can be registered and looked up under their real names.
/// </summary>
public sealed class GodotCatalog
{
	readonly Dictionary<string, GodotAsset> _assets = new( StringComparer.OrdinalIgnoreCase );

	public IReadOnlyCollection<GodotAsset> Assets => _assets.Values;

	/// <summary>Source path to the file that replaces it (imported data or compiled script).</summary>
	public IReadOnlyDictionary<string, string> Remaps => _remaps;
	readonly Dictionary<string, string> _remaps = new( StringComparer.OrdinalIgnoreCase );

	public GodotAsset Find( string path ) => _assets.TryGetValue( GodotPath.Normalize( path ), out var asset ) ? asset : null;

	/// <summary>The file in the pack to load for a resource path, following imports and remaps.</summary>
	public string Resolve( string path )
	{
		path = GodotPath.Normalize( path );
		return _remaps.TryGetValue( path, out var target ) ? target : path;
	}

	public GodotCatalog( PckArchive pack )
	{
		foreach ( var entry in pack.Entries )
		{
			var path = entry.Path;

			if ( path.EndsWith( ".import", StringComparison.OrdinalIgnoreCase ) || path.EndsWith( ".remap", StringComparison.OrdinalIgnoreCase ) )
			{
				var source = path[..path.LastIndexOf( '.' )];
				var import = ImportFile.Parse( source, pack.ReadText( path ) );

				// Prefer desktop (S3TC) texture variants over mobile (ETC2) ones.
				var data = import.DataPath( "s3tc", "etc2", "etc", "pvrtc" );
				if ( data is null || !pack.Contains( data ) )
					continue;

				_remaps[import.SourcePath] = data;

				var kind = ImportedKind( import );
				if ( kind != GodotAssetKind.Other )
					_assets[import.SourcePath] = new GodotAsset( kind, import.SourcePath, data, import );

				continue;
			}

			if ( path.StartsWith( ".import/", StringComparison.OrdinalIgnoreCase ) )
				continue;

			var raw = RawKind( path );
			if ( raw != GodotAssetKind.Other && !_assets.ContainsKey( path ) )
				_assets[path] = new GodotAsset( raw, path, path, null );
		}
	}

	static GodotAssetKind ImportedKind( ImportFile import ) => import.Type switch
	{
		"StreamTexture" => GodotAssetKind.Texture,
		"AudioStreamSample" or "AudioStreamOGGVorbis" or "AudioStreamMP3" => GodotAssetKind.Sound,
		"PackedScene" => GodotAssetKind.Scene,
		"Mesh" or "ArrayMesh" => GodotAssetKind.Mesh,
		_ => GodotAssetKind.Other,
	};

	static GodotAssetKind RawKind( string path ) => GodotPath.Extension( path ) switch
	{
		"png" or "jpg" or "jpeg" or "webp" => GodotAssetKind.Texture,
		"wav" or "ogg" or "mp3" => GodotAssetKind.Sound,
		"tscn" or "scn" => GodotAssetKind.Scene,
		"mesh" => GodotAssetKind.Mesh,
		"material" or "tres" => GodotAssetKind.Material,
		_ => GodotAssetKind.Other,
	};
}
