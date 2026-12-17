using System;

namespace CrueltySquad.Godot;

/// <summary>Transform maths on the Godot value types, in Godot's conventions (basis rows, column vectors).</summary>
public static class GdMath
{
	public static GdTransform Identity { get; } = new( new GdBasis( new( 1, 0, 0 ), new( 0, 1, 0 ), new( 0, 0, 1 ) ), new() );

	public static GdVector3 Add( GdVector3 a, GdVector3 b ) => new( a.X + b.X, a.Y + b.Y, a.Z + b.Z );
	public static GdVector3 Sub( GdVector3 a, GdVector3 b ) => new( a.X - b.X, a.Y - b.Y, a.Z - b.Z );
	public static GdVector3 Scale( GdVector3 a, float s ) => new( a.X * s, a.Y * s, a.Z * s );
	public static float Dot( GdVector3 a, GdVector3 b ) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
	public static float Length( GdVector3 a ) => MathF.Sqrt( Dot( a, a ) );

	/// <summary>Basis times vector (rotation and scale only).</summary>
	public static GdVector3 Rotate( GdBasis b, GdVector3 v ) => new( Dot( b.Row0, v ), Dot( b.Row1, v ), Dot( b.Row2, v ) );

	public static GdVector3 Apply( GdTransform t, GdVector3 v ) => Add( Rotate( t.Basis, v ), t.Origin );

	public static GdVector3 ApplyNormal( GdTransform t, GdVector3 n ) => GodotMesh.Normalize( Rotate( t.Basis, n ) );

	/// <summary>parent * child: the child's local transform expressed in the parent's space.</summary>
	public static GdTransform Multiply( GdTransform parent, GdTransform child )
	{
		var p = parent.Basis;
		var c = child.Basis;

		GdVector3 Col( GdBasis b, int i ) => i switch
		{
			0 => new( b.Row0.X, b.Row1.X, b.Row2.X ),
			1 => new( b.Row0.Y, b.Row1.Y, b.Row2.Y ),
			_ => new( b.Row0.Z, b.Row1.Z, b.Row2.Z ),
		};

		GdVector3 Row( GdVector3 row ) => new( Dot( row, Col( c, 0 ) ), Dot( row, Col( c, 1 ) ), Dot( row, Col( c, 2 ) ) );

		return new GdTransform( new GdBasis( Row( p.Row0 ), Row( p.Row1 ), Row( p.Row2 ) ), Apply( parent, child.Origin ) );
	}

	/// <summary>Average scale of a basis, for radii of spheres and capsules.</summary>
	public static float UniformScale( GdBasis b )
	{
		var x = Length( new GdVector3( b.Row0.X, b.Row1.X, b.Row2.X ) );
		var y = Length( new GdVector3( b.Row0.Y, b.Row1.Y, b.Row2.Y ) );
		var z = Length( new GdVector3( b.Row0.Z, b.Row1.Z, b.Row2.Z ) );
		return (x + y + z) / 3;
	}

	/// <summary>True when the basis mirrors space (negative determinant), which flips triangle winding.</summary>
	public static bool IsMirrored( GdBasis b ) =>
		Dot( b.Row0, new GdVector3( b.Row1.Y * b.Row2.Z - b.Row1.Z * b.Row2.Y, b.Row1.Z * b.Row2.X - b.Row1.X * b.Row2.Z, b.Row1.X * b.Row2.Y - b.Row1.Y * b.Row2.X ) ) < 0;

	/// <summary>The inverse of an affine transform (general 3x3 inverse, so scaled bases work too).</summary>
	public static GdTransform Inverse( GdTransform t )
	{
		var b = t.Basis;
		float a00 = b.Row0.X, a01 = b.Row0.Y, a02 = b.Row0.Z;
		float a10 = b.Row1.X, a11 = b.Row1.Y, a12 = b.Row1.Z;
		float a20 = b.Row2.X, a21 = b.Row2.Y, a22 = b.Row2.Z;

		var c00 = a11 * a22 - a12 * a21;
		var c01 = a12 * a20 - a10 * a22;
		var c02 = a10 * a21 - a11 * a20;
		var det = a00 * c00 + a01 * c01 + a02 * c02;
		if ( MathF.Abs( det ) < 1e-12f )
			return Identity;

		var inv = 1 / det;
		var basis = new GdBasis(
			new GdVector3( c00 * inv, (a02 * a21 - a01 * a22) * inv, (a01 * a12 - a02 * a11) * inv ),
			new GdVector3( c01 * inv, (a00 * a22 - a02 * a20) * inv, (a02 * a10 - a00 * a12) * inv ),
			new GdVector3( c02 * inv, (a01 * a20 - a00 * a21) * inv, (a00 * a11 - a01 * a10) * inv ) );

		var origin = Rotate( basis, t.Origin );
		return new GdTransform( basis, new GdVector3( -origin.X, -origin.Y, -origin.Z ) );
	}

	/// <summary>A rotation and scale basis, as Godot's <c>Basis(quat).scaled(scale)</c>.</summary>
	public static GdBasis BasisFrom( GdQuat q, GdVector3 scale )
	{
		q = Normalize( q );
		float x = q.X, y = q.Y, z = q.Z, w = q.W;
		float xx = x * x * 2, yy = y * y * 2, zz = z * z * 2, xy = x * y * 2, xz = x * z * 2, yz = y * z * 2, wx = w * x * 2, wy = w * y * 2, wz = w * z * 2;

		// Columns scaled by scale (Basis.scaled_local: each axis keeps its own length).
		return new GdBasis(
			new GdVector3( (1 - yy - zz) * scale.X, (xy - wz) * scale.Y, (xz + wy) * scale.Z ),
			new GdVector3( (xy + wz) * scale.X, (1 - xx - zz) * scale.Y, (yz - wx) * scale.Z ),
			new GdVector3( (xz - wy) * scale.X, (yz + wx) * scale.Y, (1 - xx - yy) * scale.Z ) );
	}

	public static GdTransform TransformFrom( GdVector3 position, GdQuat rotation, GdVector3 scale ) =>
		new( BasisFrom( rotation, scale ), position );

	/// <summary>The rotation of a basis, with any scale removed.</summary>
	public static GdQuat QuatFrom( GdBasis b )
	{
		GdVector3 Col( int i ) => i switch
		{
			0 => new( b.Row0.X, b.Row1.X, b.Row2.X ),
			1 => new( b.Row0.Y, b.Row1.Y, b.Row2.Y ),
			_ => new( b.Row0.Z, b.Row1.Z, b.Row2.Z ),
		};

		var x = GodotMesh.Normalize( Col( 0 ) );
		var y = GodotMesh.Normalize( Col( 1 ) );
		var z = GodotMesh.Normalize( Col( 2 ) );
		float m00 = x.X, m10 = x.Y, m20 = x.Z, m01 = y.X, m11 = y.Y, m21 = y.Z, m02 = z.X, m12 = z.Y, m22 = z.Z;

		var trace = m00 + m11 + m22;
		GdQuat q;
		if ( trace > 0 )
		{
			var s = MathF.Sqrt( trace + 1 ) * 2;
			q = new GdQuat( (m21 - m12) / s, (m02 - m20) / s, (m10 - m01) / s, s / 4 );
		}
		else if ( m00 > m11 && m00 > m22 )
		{
			var s = MathF.Sqrt( 1 + m00 - m11 - m22 ) * 2;
			q = new GdQuat( s / 4, (m01 + m10) / s, (m02 + m20) / s, (m21 - m12) / s );
		}
		else if ( m11 > m22 )
		{
			var s = MathF.Sqrt( 1 + m11 - m00 - m22 ) * 2;
			q = new GdQuat( (m01 + m10) / s, s / 4, (m12 + m21) / s, (m02 - m20) / s );
		}
		else
		{
			var s = MathF.Sqrt( 1 + m22 - m00 - m11 ) * 2;
			q = new GdQuat( (m02 + m20) / s, (m12 + m21) / s, s / 4, (m10 - m01) / s );
		}

		return Normalize( q );
	}

	public static GdQuat Normalize( GdQuat q )
	{
		var l = MathF.Sqrt( q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W );
		return l < 1e-12f ? new GdQuat( 0, 0, 0, 1 ) : new GdQuat( q.X / l, q.Y / l, q.Z / l, q.W / l );
	}

	public static GdVector3 Lerp( GdVector3 a, GdVector3 b, float t ) => new( a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t );

	/// <summary>Spherical interpolation along the shorter arc.</summary>
	public static GdQuat Slerp( GdQuat a, GdQuat b, float t )
	{
		var dot = a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;
		if ( dot < 0 )
		{
			b = new GdQuat( -b.X, -b.Y, -b.Z, -b.W );
			dot = -dot;
		}

		if ( dot > 0.9995f )
			return Normalize( new GdQuat( a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t, a.W + (b.W - a.W) * t ) );

		var theta = MathF.Acos( dot );
		var sin = MathF.Sin( theta );
		var wa = MathF.Sin( (1 - t) * theta ) / sin;
		var wb = MathF.Sin( t * theta ) / sin;
		return new GdQuat( a.X * wa + b.X * wb, a.Y * wa + b.Y * wb, a.Z * wa + b.Z * wb, a.W * wa + b.W * wb );
	}
}
