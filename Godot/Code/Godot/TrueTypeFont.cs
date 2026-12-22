using System;
using System.Collections.Generic;
using System.IO;

namespace CrueltySquad.Godot;

/// <summary>A line of text drawn from a font: its coverage, 0-255 a pixel.</summary>
public sealed record FontLine( byte[] Coverage, int Width, int Height );

/// <summary>
/// Reads a .ttf (Godot's DynamicFontData is the font file as it is) and draws lines of text with it, laid out as
/// Godot 3's DynamicFont does. Only the tables' parts it needs are read, through <c>read( offset, length )</c>: one of
/// Cruelty Squad's two HUD fonts is 36 MB, over what s&box's own Bitmap.CreateFromGlyph takes. Outlines only, no hinting.
/// </summary>
public sealed class TrueTypeFont
{
	const int MaxCompositeDepth = 6;

	readonly Func<long, int, byte[]> _read;
	readonly Dictionary<string, (long Offset, int Length)> _tables = [];
	readonly byte[] _cmap;
	readonly byte[] _loca;
	readonly byte[] _hmtx;
	readonly bool _longLoca;
	readonly int _glyphs;
	readonly int _advances;

	public int UnitsPerEm { get; }
	public int Ascent { get; }
	public int Descent { get; }

	public TrueTypeFont( byte[] data ) : this( ( offset, length ) => data.AsSpan( checked((int)offset), length ).ToArray() )
	{
	}

	public TrueTypeFont( Func<long, int, byte[]> read )
	{
		_read = read;

		var count = U16( read( 0, 12 ), 4 );
		var directory = read( 12, count * 16 );
		for ( var i = 0; i < count; i++ )
		{
			var at = i * 16;
			var tag = string.Create( 4, (directory, at), static ( chars, s ) =>
			{
				for ( var c = 0; c < 4; c++ )
					chars[c] = (char)s.directory[s.at + c];
			} );
			_tables[tag] = (U32( directory, at + 8 ), checked((int)U32( directory, at + 12 )));
		}

		var head = Table( "head" );
		UnitsPerEm = U16( head, 18 );
		_longLoca = S16( head, 50 ) != 0;
		var hhea = Table( "hhea" );
		Ascent = S16( hhea, 4 );
		Descent = -S16( hhea, 6 );
		_advances = U16( hhea, 34 );
		_glyphs = U16( Table( "maxp" ), 4 );
		_hmtx = Table( "hmtx" );
		_loca = Table( "loca" );
		_cmap = Table( "cmap" );
		if ( UnitsPerEm == 0 || _advances == 0 || !_tables.ContainsKey( "glyf" ) )
			throw new InvalidDataException( "Not a TrueType outline font." );
	}

	/// <summary>
	/// Draws <paramref name="text"/> at a DynamicFont's <paramref name="size"/> (pixels to the em) with its
	/// <paramref name="spacing"/> (extra_spacing_char) after each letter, everything <paramref name="scale"/> times as big.
	/// The line is as high as Godot's label for it: the ascent and the descent, each rounded up to a pixel of the
	/// unscaled size. Advances are whole pixels of that size too. <paramref name="padding"/> pixels (unscaled) go round
	/// all of that, for the letters that reach out of it.
	/// </summary>
	public FontLine Draw( string text, int size, int spacing = 0, int scale = 1, int padding = 0 )
	{
		var units = (float)size / UnitsPerEm;
		var ascent = (int)MathF.Ceiling( Ascent * units );
		var height = (ascent + (int)MathF.Ceiling( Descent * units ) + padding * 2) * scale;
		var baseline = (ascent + padding) * scale;

		var width = padding;
		var pens = new List<(int Glyph, int X)>();
		foreach ( var c in text )
		{
			var glyph = GlyphIndex( c );
			pens.Add( (glyph, width) );
			width += (int)MathF.Round( Advance( glyph ) * units ) + spacing;
		}
		width = Math.Max( width + padding, 1 ) * scale;

		var line = new byte[width * height];
		var coverage = new float[(width + 1) * height];
		foreach ( var (glyph, x) in pens )
		{
			var contours = new List<List<OutlinePoint>>();
			AddOutline( glyph, 1, 0, 0, 1, 0, 0, contours, 0 );
			if ( contours.Count == 0 )
				continue;

			Array.Clear( coverage );
			var raster = new Raster( coverage, width, height );
			foreach ( var contour in contours )
				raster.Contour( contour, units * scale, x * scale, baseline );
			raster.AddTo( line );
		}

		return new FontLine( line, width, height );
	}

	readonly record struct OutlinePoint( float X, float Y, bool OnCurve );

	int Advance( int glyph ) => U16( _hmtx, Math.Min( glyph, _advances - 1 ) * 4 );

	/// <summary>A character's glyph from the Unicode character maps (formats 4 and 12), or 0, the missing glyph.</summary>
	int GlyphIndex( int character )
	{
		var count = U16( _cmap, 2 );
		for ( var i = 0; i < count; i++ )
		{
			var platform = U16( _cmap, 4 + i * 8 );
			if ( platform != 0 && platform != 3 )
				continue;
			var at = (int)U32( _cmap, 8 + i * 8 );
			var glyph = U16( _cmap, at ) switch
			{
				4 => FromSegments( at, character ),
				12 => FromGroups( at, character ),
				_ => 0,
			};
			if ( glyph != 0 )
				return glyph;
		}
		return 0;
	}

	int FromSegments( int at, int character )
	{
		if ( character > 0xffff )
			return 0;
		var segments = U16( _cmap, at + 6 ) / 2;
		var ends = at + 14;
		var starts = ends + segments * 2 + 2;
		var deltas = starts + segments * 2;
		var ranges = deltas + segments * 2;
		for ( var i = 0; i < segments; i++ )
		{
			if ( character > U16( _cmap, ends + i * 2 ) )
				continue;
			var start = U16( _cmap, starts + i * 2 );
			if ( character < start )
				return 0;
			var delta = U16( _cmap, deltas + i * 2 );
			var range = U16( _cmap, ranges + i * 2 );
			if ( range == 0 )
				return (character + delta) & 0xffff;
			var glyph = U16( _cmap, ranges + i * 2 + range + (character - start) * 2 );
			return glyph == 0 ? 0 : (glyph + delta) & 0xffff;
		}
		return 0;
	}

	int FromGroups( int at, int character )
	{
		var groups = U32( _cmap, at + 12 );
		for ( var i = 0; i < groups; i++ )
		{
			var group = at + 16 + i * 12;
			if ( character >= U32( _cmap, group ) && character <= U32( _cmap, group + 4 ) )
				return (int)(U32( _cmap, group + 8 ) + character - U32( _cmap, group ));
		}
		return 0;
	}

	/// <summary>Adds a glyph's contours in font units, through a 2×2 matrix and offset; composite glyphs add their parts'.</summary>
	void AddOutline( int glyph, float xx, float xy, float yx, float yy, float dx, float dy, List<List<OutlinePoint>> contours, int depth )
	{
		if ( glyph >= _glyphs || depth > MaxCompositeDepth )
			return;
		var from = _longLoca ? U32( _loca, glyph * 4 ) : U16( _loca, glyph * 2 ) * 2u;
		var to = _longLoca ? U32( _loca, glyph * 4 + 4 ) : U16( _loca, glyph * 2 + 2 ) * 2u;
		if ( to <= from )
			return;

		var data = _read( _tables["glyf"].Offset + from, (int)(to - from) );
		var count = S16( data, 0 );
		if ( count < 0 )
		{
			AddParts( data, xx, xy, yx, yy, dx, dy, contours, depth );
			return;
		}

		var points = count == 0 ? 0 : U16( data, 10 + (count - 1) * 2 ) + 1;
		var at = 10 + count * 2;
		at += 2 + U16( data, at ); // instructions

		var flags = new byte[points];
		for ( var i = 0; i < points; )
		{
			var flag = data[at++];
			var repeats = (flag & 8) != 0 ? data[at++] : 0;
			for ( var r = 0; r <= repeats && i < points; r++ )
				flags[i++] = flag;
		}

		var xs = Coordinates( data, ref at, flags, 2, 16 );
		var ys = Coordinates( data, ref at, flags, 4, 32 );
		var first = 0;
		for ( var c = 0; c < count; c++ )
		{
			var last = U16( data, 10 + c * 2 );
			var contour = new List<OutlinePoint>( last - first + 1 );
			for ( var i = first; i <= last; i++ )
				contour.Add( new OutlinePoint( xs[i] * xx + ys[i] * yx + dx, xs[i] * xy + ys[i] * yy + dy, (flags[i] & 1) != 0 ) );
			contours.Add( contour );
			first = last + 1;
		}
	}

	static int[] Coordinates( byte[] data, ref int at, byte[] flags, int isShort, int isSame )
	{
		var values = new int[flags.Length];
		var value = 0;
		for ( var i = 0; i < flags.Length; i++ )
		{
			if ( (flags[i] & isShort) != 0 )
			{
				value += (flags[i] & isSame) != 0 ? data[at] : -data[at];
				at++;
			}
			else if ( (flags[i] & isSame) == 0 )
			{
				value += S16( data, at );
				at += 2;
			}
			values[i] = value;
		}
		return values;
	}

	void AddParts( byte[] data, float xx, float xy, float yx, float yy, float dx, float dy, List<List<OutlinePoint>> contours, int depth )
	{
		var at = 10;
		int flags;
		do
		{
			flags = U16( data, at );
			var glyph = U16( data, at + 2 );
			at += 4;

			// Offsets are words or bytes; parts placed by matching points (without flag 2) aren't used by these fonts.
			float x, y;
			if ( (flags & 1) != 0 )
			{
				(x, y) = (S16( data, at ), S16( data, at + 2 ));
				at += 4;
			}
			else
			{
				(x, y) = ((sbyte)data[at], (sbyte)data[at + 1]);
				at += 2;
			}
			if ( (flags & 2) == 0 )
				(x, y) = (0, 0);

			float a = 1, b = 0, c = 0, d = 1;
			if ( (flags & 8) != 0 )
			{
				a = d = S16( data, at ) / 16384f;
				at += 2;
			}
			else if ( (flags & 0x40) != 0 )
			{
				(a, d) = (S16( data, at ) / 16384f, S16( data, at + 2 ) / 16384f);
				at += 4;
			}
			else if ( (flags & 0x80) != 0 )
			{
				(a, b, c, d) = (S16( data, at ) / 16384f, S16( data, at + 2 ) / 16384f, S16( data, at + 4 ) / 16384f, S16( data, at + 6 ) / 16384f);
				at += 8;
			}

			AddOutline( glyph,
				a * xx + b * yx, a * xy + b * yy, c * xx + d * yx, c * xy + d * yy,
				x * xx + y * yx + dx, x * xy + y * yy + dy, contours, depth + 1 );
		}
		while ( (flags & 0x20) != 0 );
	}

	byte[] Table( string tag ) => _tables.TryGetValue( tag, out var table )
		? _read( table.Offset, table.Length )
		: throw new InvalidDataException( $"The font has no {tag} table." );

	static ushort U16( byte[] data, int at ) => (ushort)(data[at] << 8 | data[at + 1]);
	static short S16( byte[] data, int at ) => (short)U16( data, at );
	static uint U32( byte[] data, int at ) => (uint)(data[at] << 24 | data[at + 1] << 16 | data[at + 2] << 8 | data[at + 3]);

	/// <summary>
	/// Fills outlines by signed area: each edge leaves, on every row it crosses, how much of the pixels to its right it
	/// covers, and a running sum along the row turns that into each pixel's coverage.
	/// </summary>
	readonly struct Raster( float[] area, int width, int height )
	{
		const int CurveSteps = 8;
		readonly int _stride = width + 1;

		public void Contour( List<OutlinePoint> contour, float scale, float x, float y )
		{
			if ( contour.Count < 2 )
				return;
			(float X, float Y) At( OutlinePoint p ) => (x + p.X * scale, y - p.Y * scale);
			static (float X, float Y) Middle( (float X, float Y) a, (float X, float Y) b ) => ((a.X + b.X) / 2, (a.Y + b.Y) / 2);

			// Start on the curve: at an on-curve point, or halfway between two controls where there's none.
			var start = contour.FindIndex( p => p.OnCurve );
			var origin = start >= 0 ? At( contour[start] ) : Middle( At( contour[^1] ), At( contour[0] ) );
			var pen = origin;
			(float X, float Y)? control = null;
			for ( var i = 1; i <= contour.Count; i++ )
			{
				var point = contour[(Math.Max( start, -1 ) + i) % contour.Count];
				var to = At( point );
				if ( point.OnCurve )
				{
					Curve( pen, control, to );
					pen = to;
					control = null;
					continue;
				}
				if ( control is { } previous )
				{
					var middle = Middle( previous, to );
					Curve( pen, previous, middle );
					pen = middle;
				}
				control = to;
			}
			Curve( pen, control, origin );
		}

		void Curve( (float X, float Y) from, (float X, float Y)? control, (float X, float Y) to )
		{
			if ( control is not { } c )
			{
				Line( from, to );
				return;
			}
			var last = from;
			for ( var i = 1; i <= CurveSteps; i++ )
			{
				var t = (float)i / CurveSteps;
				var u = 1 - t;
				var next = (u * u * from.X + 2 * u * t * c.X + t * t * to.X, u * u * from.Y + 2 * u * t * c.Y + t * t * to.Y);
				Line( last, next );
				last = next;
			}
		}

		void Line( (float X, float Y) a, (float X, float Y) b )
		{
			if ( a.Y == b.Y )
				return;
			var direction = 1f;
			if ( a.Y > b.Y )
				(a, b, direction) = (b, a, -1f);

			var slope = (b.X - a.X) / (b.Y - a.Y);
			var end = Math.Min( (int)MathF.Ceiling( b.Y ), height );
			for ( var row = Math.Max( (int)MathF.Floor( a.Y ), 0 ); row < end; row++ )
			{
				var top = MathF.Max( a.Y, row );
				var bottom = MathF.Min( b.Y, row + 1 );
				if ( bottom <= top )
					continue;
				var x0 = Math.Clamp( a.X + (top - a.Y) * slope, 0, width );
				var x1 = Math.Clamp( a.X + (bottom - a.Y) * slope, 0, width );
				if ( x0 > x1 )
					(x0, x1) = (x1, x0);
				Row( row * _stride, x0, x1, (bottom - top) * direction );
			}
		}

		/// <summary>One row's piece of an edge, from x0 to x1 and as much of the row high as <paramref name="amount"/>.</summary>
		void Row( int row, float x0, float x1, float amount )
		{
			var first = Math.Min( (int)x0, width - 1 );
			var last = Math.Min( (int)MathF.Ceiling( x1 ), width );
			if ( last <= first + 1 )
			{
				var right = first + 1 - (x0 + x1) / 2;
				area[row + first] += amount * right;
				area[row + first + 1] += amount * (1 - right);
				return;
			}

			// Slanted over several pixels: what's covered by each pixel's right edge, less what was by its left.
			var per = amount / (x1 - x0);
			var before = 0f;
			var sum = 0f;
			for ( var x = first; x < last; x++ )
			{
				var from = MathF.Max( x0, x );
				var to = MathF.Min( x1, x + 1 );
				var covered = before + per * (to - from) * (x + 1 - (from + to) / 2);
				area[row + x] += covered - sum;
				sum = covered;
				before += per * (to - from);
			}
			area[row + last] += amount - sum;
		}

		public void AddTo( byte[] line )
		{
			for ( var y = 0; y < height; y++ )
			{
				var sum = 0f;
				for ( var x = 0; x < width; x++ )
				{
					sum += area[y * _stride + x];
					var value = (int)(MathF.Min( MathF.Abs( sum ), 1 ) * 255 + 0.5f);
					if ( value > 0 )
						line[y * width + x] = (byte)Math.Min( line[y * width + x] + value, 255 );
				}
			}
		}
	}
}
