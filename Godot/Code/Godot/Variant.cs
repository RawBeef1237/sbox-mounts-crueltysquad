namespace CrueltySquad.Godot;

// Plain value types for Godot 3 variants. They're kept separate from s&box's math types so the
// format code has no engine dependency and can be tested on its own; converters live with the loaders.

public readonly record struct GdVector2( float X, float Y );
public readonly record struct GdVector3( float X, float Y, float Z );
public readonly record struct GdColor( float R, float G, float B, float A );
public readonly record struct GdQuat( float X, float Y, float Z, float W );
public readonly record struct GdPlane( GdVector3 Normal, float D );
public readonly record struct GdRect2( GdVector2 Position, GdVector2 Size );
public readonly record struct GdAabb( GdVector3 Position, GdVector3 Size );

/// <summary>3x3 basis stored by rows, as Godot does (<c>elements[row]</c>).</summary>
public readonly record struct GdBasis( GdVector3 Row0, GdVector3 Row1, GdVector3 Row2 );

public readonly record struct GdTransform( GdBasis Basis, GdVector3 Origin );
public readonly record struct GdTransform2D( GdVector2 X, GdVector2 Y, GdVector2 Origin );

public sealed record GdNodePath( string[] Names, string[] SubNames, bool Absolute )
{
	public override string ToString() =>
		(Absolute ? "/" : "") + string.Join( "/", Names ) + (SubNames.Length > 0 ? ":" + string.Join( ":", SubNames ) : "");
}

/// <summary>
/// A reference to another resource: either one inside the same file (<see cref="LocalId"/>)
/// or an external one (<see cref="Path"/>, already normalized).
/// </summary>
public sealed record GdResourceRef( bool External, int LocalId, string Path, string Type )
{
	public static GdResourceRef Local( int id ) => new( false, id, null, null );
	public static GdResourceRef Extern( string path, string type ) => new( true, -1, GodotPath.Normalize( path ), type );
}

/// <summary>A resource with its type and properties, from a binary or text resource file.</summary>
public sealed class GdResource
{
	public string Type { get; init; }

	/// <summary>Sub-resource id (the N in <c>local://N</c>), or -1 for the main resource.</summary>
	public int LocalId { get; init; } = -1;

	public Dictionary<string, object> Properties { get; } = new();

	public object this[string name] => Properties.TryGetValue( name, out var value ) ? value : null;

	public T Get<T>( string name, T fallback = default ) => Properties.TryGetValue( name, out var value ) && value is T t ? t : fallback;

	public int GetInt( string name, int fallback = 0 ) => this[name] switch
	{
		int i => i,
		long l => (int)l,
		bool b => b ? 1 : 0,
		float f => (int)f,
		double d => (int)d,
		_ => fallback
	};

	public float GetFloat( string name, float fallback = 0 ) => this[name] switch
	{
		float f => f,
		double d => (float)d,
		int i => i,
		long l => l,
		_ => fallback
	};

	public bool GetBool( string name, bool fallback = false ) => this[name] switch
	{
		bool b => b,
		int i => i != 0,
		long l => l != 0,
		_ => fallback
	};

	public override string ToString() => LocalId >= 0 ? $"{Type} (local://{LocalId})" : Type;
}
