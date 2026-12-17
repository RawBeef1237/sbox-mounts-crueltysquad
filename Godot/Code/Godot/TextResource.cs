using System;
using System.Globalization;
using System.Text;

namespace CrueltySquad.Godot;

/// <summary>A resource file whose sub-resources can be looked up by reference.</summary>
public interface IGodotResourceFile
{
	/// <summary>The file's main resource; null for scenes, which are made of nodes.</summary>
	GdResource Main { get; }

	/// <summary>Finds a resource inside this file, or null for external or unknown references.</summary>
	GdResource Resolve( GdResourceRef reference );
}

/// <summary>One <c>[node]</c> of a text scene.</summary>
public sealed class SceneNode
{
	public string Name { get; init; }
	public string Type { get; init; }

	/// <summary>Parent path as written: null for the root, <c>"."</c> for children of the root, <c>"A/B"</c> deeper.</summary>
	public string Parent { get; init; }

	/// <summary>The scene this node instances, if any.</summary>
	public GdResourceRef Instance { get; init; }

	public Dictionary<string, object> Properties { get; } = new();

	/// <summary>This node's path from the root, in the same form other nodes use for <see cref="Parent"/>.</summary>
	public string Path => Parent is null ? "." : Parent == "." ? Name : $"{Parent}/{Name}";

	public object this[string name] => Properties.TryGetValue( name, out var value ) ? value : null;

	public override string ToString() => $"{Path} ({Type ?? "instance"})";
}

/// <summary>
/// A Godot 3 text resource or scene (<c>.tres</c> / <c>.tscn</c>, format 2).
/// </summary>
public sealed class TextResource : IGodotResourceFile
{
	public string Kind { get; private set; }
	public int Format { get; private set; }

	public GdResource Main { get; private set; }

	public Dictionary<int, (string Path, string Type)> External { get; } = [];
	public Dictionary<int, GdResource> SubResources { get; } = [];
	public List<SceneNode> Nodes { get; } = [];

	public bool IsScene => Kind == "gd_scene";

	public GdResource Resolve( GdResourceRef reference ) =>
		reference is { External: false } && SubResources.TryGetValue( reference.LocalId, out var resource ) ? resource : null;

	public static TextResource Parse( string text )
	{
		var resource = new TextResource();
		new Parser( text, resource ).Run();
		return resource;
	}

	sealed class Parser( string text, TextResource target )
	{
		readonly string _s = text;
		readonly TextResource _target = target;
		int _i;

		public void Run()
		{
			Dictionary<string, object> current = null;

			while ( true )
			{
				SkipWhitespace();
				if ( _i >= _s.Length )
					break;

				if ( _s[_i] == '[' )
				{
					current = Section();
					continue;
				}

				var key = Key();
				SkipWhitespace();
				Expect( '=' );
				var value = Value();

				if ( current is not null )
					current[key] = value;
			}
		}

		Dictionary<string, object> Section()
		{
			_i++; // [
			var tag = Identifier();
			var attributes = new Dictionary<string, object>();

			while ( true )
			{
				SkipWhitespace();
				if ( Peek() == ']' ) { _i++; break; }

				var key = Key();
				SkipWhitespace();
				Expect( '=' );
				attributes[key] = Value();
			}

			switch ( tag )
			{
				case "gd_scene":
				case "gd_resource":
					_target.Kind = tag;
					_target.Format = AsInt( attributes.GetValueOrDefault( "format" ) );
					if ( tag == "gd_resource" )
						_target.Main = new GdResource { Type = attributes.GetValueOrDefault( "type" ) as string };
					return null;

				case "ext_resource":
				{
					var id = AsInt( attributes.GetValueOrDefault( "id" ) );
					var path = GodotPath.Normalize( attributes.GetValueOrDefault( "path" ) as string );
					_target.External[id] = (path, attributes.GetValueOrDefault( "type" ) as string);
					return null;
				}

				case "sub_resource":
				{
					var id = AsInt( attributes.GetValueOrDefault( "id" ) );
					var sub = new GdResource { Type = attributes.GetValueOrDefault( "type" ) as string, LocalId = id };
					_target.SubResources[id] = sub;
					return sub.Properties;
				}

				case "resource":
					_target.Main ??= new GdResource();
					return _target.Main.Properties;

				case "node":
				{
					var node = new SceneNode
					{
						Name = attributes.GetValueOrDefault( "name" ) as string,
						Type = attributes.GetValueOrDefault( "type" ) as string,
						Parent = attributes.GetValueOrDefault( "parent" ) as string,
						Instance = attributes.GetValueOrDefault( "instance" ) as GdResourceRef,
					};
					_target.Nodes.Add( node );
					return node.Properties;
				}

				default:
					return null; // connection, editable, ...
			}
		}

		static int AsInt( object value ) => value switch
		{
			int i => i,
			long l => (int)l,
			string s when int.TryParse( s, out var n ) => n,
			_ => -1,
		};

		// ---- Lexing

		char Peek() => _i < _s.Length ? _s[_i] : '\0';

		void Expect( char c )
		{
			if ( Peek() != c )
				throw new InvalidDataException( $"Expected '{c}' at {Location()}" );
			_i++;
		}

		string Location()
		{
			var line = 1;
			for ( var k = 0; k < _i && k < _s.Length; k++ ) if ( _s[k] == '\n' ) line++;
			return $"line {line}";
		}

		void SkipWhitespace()
		{
			while ( _i < _s.Length )
			{
				var c = _s[_i];
				if ( c is ' ' or '\t' or '\r' or '\n' ) { _i++; continue; }
				if ( c == ';' ) { while ( _i < _s.Length && _s[_i] != '\n' ) _i++; continue; }
				break;
			}
		}

		string Identifier()
		{
			var start = _i;
			while ( _i < _s.Length && (char.IsLetterOrDigit( _s[_i] ) || _s[_i] == '_') ) _i++;
			return _s[start.._i];
		}

		string Key()
		{
			if ( Peek() == '"' )
				return String();

			var start = _i;
			while ( _i < _s.Length && _s[_i] is not (' ' or '\t' or '\r' or '\n' or '=') ) _i++;
			return _s[start.._i];
		}

		string String()
		{
			Expect( '"' );
			var sb = new StringBuilder();

			while ( _i < _s.Length )
			{
				var c = _s[_i++];
				if ( c == '"' )
					return sb.ToString();

				if ( c != '\\' || _i >= _s.Length )
				{
					sb.Append( c );
					continue;
				}

				var e = _s[_i++];
				switch ( e )
				{
					case 'n': sb.Append( '\n' ); break;
					case 't': sb.Append( '\t' ); break;
					case 'r': sb.Append( '\r' ); break;
					case 'b': sb.Append( '\b' ); break;
					case 'f': sb.Append( '\f' ); break;
					case 'u' when _i + 4 <= _s.Length:
					{
						var code = 0;
						for ( var k = 0; k < 4; k++ )
						{
							var h = _s[_i + k];
							code = code * 16 + (h >= '0' && h <= '9' ? h - '0' : h >= 'a' && h <= 'f' ? h - 'a' + 10 : h >= 'A' && h <= 'F' ? h - 'A' + 10 : 0);
						}
						sb.Append( (char)code );
						_i += 4;
						break;
					}
					default: sb.Append( e ); break;
				}
			}

			throw new InvalidDataException( "Unterminated string" );
		}

		// ---- Values

		object Value()
		{
			SkipWhitespace();
			var c = Peek();

			if ( c == '"' ) return String();
			if ( c == '[' ) return Array();
			if ( c == '{' ) return Dictionary();
			if ( c == '-' || c == '.' || char.IsDigit( c ) )
			{
				if ( c == '-' && _i + 1 < _s.Length && char.IsLetter( _s[_i + 1] ) )
				{
					_i++;
					var word = Identifier();
					return word == "inf" ? float.NegativeInfinity : throw new InvalidDataException( $"Unexpected -{word} at {Location()}" );
				}
				return Number();
			}

			if ( char.IsLetter( c ) || c == '_' )
			{
				var word = Identifier();
				SkipWhitespace();

				if ( Peek() == '(' )
					return Constructor( word );

				return word switch
				{
					"true" => true,
					"false" => false,
					"null" => null,
					"nan" => float.NaN,
					"inf" => float.PositiveInfinity,
					"inf_neg" => float.NegativeInfinity,
					_ => word,
				};
			}

			throw new InvalidDataException( $"Unexpected '{c}' at {Location()}" );
		}

		List<object> Array()
		{
			Expect( '[' );
			var list = new List<object>();

			while ( true )
			{
				SkipWhitespace();
				if ( Peek() == ']' ) { _i++; return list; }
				list.Add( Value() );
				SkipWhitespace();
				if ( Peek() == ',' ) _i++;
			}
		}

		Dictionary<object, object> Dictionary()
		{
			Expect( '{' );
			var dict = new Dictionary<object, object>();

			while ( true )
			{
				SkipWhitespace();
				if ( Peek() == '}' ) { _i++; return dict; }

				var key = Value() ?? "";
				SkipWhitespace();
				Expect( ':' );
				dict[key] = Value();
				SkipWhitespace();
				if ( Peek() == ',' ) _i++;
			}
		}

		object Number()
		{
			var start = _i;
			var isFloat = false;

			if ( Peek() == '-' ) _i++;
			while ( _i < _s.Length )
			{
				var c = _s[_i];
				if ( char.IsDigit( c ) ) { _i++; continue; }
				if ( c is '.' or 'e' or 'E' ) { isFloat = true; _i++; continue; }
				if ( c is '+' or '-' && isFloat ) { _i++; continue; }
				break;
			}

			var span = _s.AsSpan( start, _i - start );

			if ( !isFloat && long.TryParse( span, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l ) )
				return l is >= int.MinValue and <= int.MaxValue ? (int)l : l;

			return (float)double.Parse( span, NumberStyles.Float, CultureInfo.InvariantCulture );
		}

		/// <summary>Reads comma-separated numbers up to the closing parenthesis (fast path for big arrays).</summary>
		List<double> Numbers()
		{
			var values = new List<double>();

			while ( true )
			{
				while ( _i < _s.Length && _s[_i] is ' ' or '\t' or '\r' or '\n' or ',' ) _i++;
				if ( Peek() == ')' ) { _i++; return values; }

				var c = Peek();
				if ( char.IsLetter( c ) || c == '-' && _i + 1 < _s.Length && char.IsLetter( _s[_i + 1] ) )
				{
					var negative = c == '-';
					if ( negative ) _i++;
					var word = Identifier();
					values.Add( word switch
					{
						"nan" => double.NaN,
						"inf" => negative ? double.NegativeInfinity : double.PositiveInfinity,
						"inf_neg" => double.NegativeInfinity,
						_ => 0,
					} );
					continue;
				}

				var start = _i;
				var simple = true;
				if ( c == '-' ) _i++;

				long whole = 0;
				while ( _i < _s.Length && char.IsDigit( _s[_i] ) )
				{
					whole = whole * 10 + (_s[_i] - '0');
					_i++;
				}

				if ( _i < _s.Length && _s[_i] is '.' or 'e' or 'E' )
				{
					simple = false;
					while ( _i < _s.Length && (char.IsDigit( _s[_i] ) || _s[_i] is '.' or 'e' or 'E' or '+' or '-') ) _i++;
				}

				if ( _i == start )
					throw new InvalidDataException( $"Expected a number at {Location()}" );

				values.Add( simple
					? (c == '-' ? -whole : whole)
					: double.Parse( _s.AsSpan( start, _i - start ), NumberStyles.Float, CultureInfo.InvariantCulture ) );
			}
		}

		List<object> Arguments()
		{
			var args = new List<object>();
			while ( true )
			{
				SkipWhitespace();
				if ( Peek() == ')' ) { _i++; return args; }
				args.Add( Value() );
				SkipWhitespace();
				if ( Peek() == ',' ) _i++;
			}
		}

		object Constructor( string name )
		{
			Expect( '(' );

			switch ( name )
			{
				case "PoolByteArray":
				{
					var n = Numbers();
					var bytes = new byte[n.Count];
					for ( var k = 0; k < bytes.Length; k++ ) bytes[k] = (byte)n[k];
					return bytes;
				}
				case "PoolIntArray":
				{
					var n = Numbers();
					var ints = new int[n.Count];
					for ( var k = 0; k < ints.Length; k++ ) ints[k] = (int)n[k];
					return ints;
				}
				case "PoolRealArray":
				{
					var n = Numbers();
					var floats = new float[n.Count];
					for ( var k = 0; k < floats.Length; k++ ) floats[k] = (float)n[k];
					return floats;
				}
				case "PoolVector2Array":
				{
					var n = Numbers();
					var v = new GdVector2[n.Count / 2];
					for ( var k = 0; k < v.Length; k++ ) v[k] = new GdVector2( (float)n[k * 2], (float)n[k * 2 + 1] );
					return v;
				}
				case "PoolVector3Array":
				{
					var n = Numbers();
					var v = new GdVector3[n.Count / 3];
					for ( var k = 0; k < v.Length; k++ ) v[k] = new GdVector3( (float)n[k * 3], (float)n[k * 3 + 1], (float)n[k * 3 + 2] );
					return v;
				}
				case "PoolColorArray":
				{
					var n = Numbers();
					var v = new GdColor[n.Count / 4];
					for ( var k = 0; k < v.Length; k++ ) v[k] = new GdColor( (float)n[k * 4], (float)n[k * 4 + 1], (float)n[k * 4 + 2], (float)n[k * 4 + 3] );
					return v;
				}
				case "Vector2": { var n = Numbers(); return new GdVector2( F( n, 0 ), F( n, 1 ) ); }
				case "Vector3": { var n = Numbers(); return V3( n, 0 ); }
				case "Rect2": { var n = Numbers(); return new GdRect2( new GdVector2( F( n, 0 ), F( n, 1 ) ), new GdVector2( F( n, 2 ), F( n, 3 ) ) ); }
				case "Plane": { var n = Numbers(); return new GdPlane( V3( n, 0 ), F( n, 3 ) ); }
				case "Quat": { var n = Numbers(); return new GdQuat( F( n, 0 ), F( n, 1 ), F( n, 2 ), F( n, 3 ) ); }
				case "AABB": { var n = Numbers(); return new GdAabb( V3( n, 0 ), V3( n, 3 ) ); }
				case "Basis": { var n = Numbers(); return new GdBasis( V3( n, 0 ), V3( n, 3 ), V3( n, 6 ) ); }
				case "Transform": { var n = Numbers(); return new GdTransform( new GdBasis( V3( n, 0 ), V3( n, 3 ), V3( n, 6 ) ), V3( n, 9 ) ); }
				case "Transform2D":
				{
					var n = Numbers();
					return new GdTransform2D( new GdVector2( F( n, 0 ), F( n, 1 ) ), new GdVector2( F( n, 2 ), F( n, 3 ) ), new GdVector2( F( n, 4 ), F( n, 5 ) ) );
				}
				case "Color": { var n = Numbers(); return new GdColor( F( n, 0 ), F( n, 1 ), F( n, 2 ), n.Count > 3 ? F( n, 3 ) : 1 ); }
				case "ExtResource":
				{
					var id = AsInt( Arguments().FirstOrDefault() );
					return _target.External.TryGetValue( id, out var ext )
						? GdResourceRef.Extern( ext.Path, ext.Type )
						: new GdResourceRef( true, -1, null, null );
				}
				case "SubResource":
					return GdResourceRef.Local( AsInt( Arguments().FirstOrDefault() ) );
				case "Resource":
					return GdResourceRef.Extern( Arguments().FirstOrDefault() as string, null );
				case "NodePath":
					return ParseNodePath( Arguments().FirstOrDefault() as string ?? "" );
				default:
					// Object(...) and anything else: keep the arguments so nothing downstream breaks.
					return Arguments();
			}
		}

		static float F( List<double> n, int index ) => index < n.Count ? (float)n[index] : 0f;
		static GdVector3 V3( List<double> n, int index ) => new( F( n, index ), F( n, index + 1 ), F( n, index + 2 ) );

		static GdNodePath ParseNodePath( string path )
		{
			var absolute = path.StartsWith( '/' );
			var parts = path.TrimStart( '/' ).Split( ':' );
			var names = parts[0].Length == 0 ? [] : parts[0].Split( '/' );
			return new GdNodePath( names, parts.Skip( 1 ).ToArray(), absolute );
		}
	}
}
