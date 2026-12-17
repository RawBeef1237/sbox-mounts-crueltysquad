using System;
using System.Text;

namespace CrueltySquad.Godot;

/// <summary>
/// Loads and caches resource files from a pack by their game path, following imports, and resolves
/// references between them. Text (.tscn/.tres) and binary (RSRC/RSCC) files look the same to callers.
/// </summary>
public sealed class GodotResources
{
	readonly PckArchive _pack;
	readonly object _lock = new();
	readonly Dictionary<string, IGodotResourceFile> _files = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, string> _texts = new( StringComparer.OrdinalIgnoreCase );

	public GodotCatalog Catalog { get; }

	public GodotResources( PckArchive pack, GodotCatalog catalog )
	{
		_pack = pack;
		Catalog = catalog;
	}

	/// <summary>Loads a resource file by its game path (e.g. <c>Imported_Mesh/Props/toilet.obj</c>), or null if it isn't in the pack.</summary>
	public IGodotResourceFile Load( string path )
	{
		if ( string.IsNullOrEmpty( path ) )
			return null;

		path = GodotPath.Normalize( path );

		lock ( _lock )
		{
			if ( _files.TryGetValue( path, out var cached ) )
				return cached;
		}

		var data = _pack.Read( Catalog.Resolve( path ) );
		IGodotResourceFile file = null;

		if ( data is not null )
		{
			file = BinaryResource.IsBinaryResource( data )
				? BinaryResource.Read( data )
				: TextResource.Parse( Encoding.UTF8.GetString( data ) );
		}

		lock ( _lock )
			_files[path] = file;

		return file;
	}

	/// <summary>A text file from the pack (shader code, JSON), cached.</summary>
	public string LoadText( string path )
	{
		path = GodotPath.Normalize( path );

		lock ( _lock )
		{
			if ( _texts.TryGetValue( path, out var cached ) )
				return cached;
		}

		var text = _pack.ReadText( Catalog.Resolve( path ) );

		lock ( _lock )
			_texts[path] = text;

		return text;
	}

	/// <summary>
	/// Resolves a reference made from inside <paramref name="context"/>: internal ones come from the same file,
	/// external ones are loaded. Returns the resource and the file it lives in, for resolving its own references.
	/// </summary>
	public (GdResource Resource, IGodotResourceFile File) Resolve( IGodotResourceFile context, GdResourceRef reference )
	{
		if ( reference is null )
			return (null, null);

		if ( !reference.External )
			return (context?.Resolve( reference ), context);

		var file = Load( reference.Path );
		return (file?.Main, file);
	}
}
