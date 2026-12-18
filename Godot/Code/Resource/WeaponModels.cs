using System;
using CrueltySquad.Godot;

namespace CrueltySquad;

public sealed partial class CrueltySquadMount
{
	SkinnedGeometry _weaponRig;
	readonly Dictionary<string, Model> _weaponModels = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The player's weapon rig (Entities/Weapon.tscn), assembled once.</summary>
	SkinnedGeometry WeaponRig
	{
		get
		{
			lock ( _cacheLock )
			{
				if ( _weaponRig is not null )
					return _weaponRig;
			}

			var rig = SkinnedAssembler.Assemble( GodotFiles, CrueltySquadWeapons.RigScene );
			foreach ( var warning in rig.Warnings )
				Log.Warning( $"Cruelty Squad: weapon rig: {warning}" );

			lock ( _cacheLock )
				return _weaponRig ??= rig;
		}
	}

	Model CachedWeaponModel( string key, Func<Model> build )
	{
		lock ( _cacheLock )
		{
			if ( _weaponModels.TryGetValue( key, out var cached ) )
				return cached;
		}

		Model model = null;
		try
		{
			model = build();
		}
		catch ( Exception e )
		{
			Log.Warning( $"Cruelty Squad: {key}: {e.Message}" );
		}

		lock ( _cacheLock )
			_weaponModels[key] = model;
		return model;
	}

	/// <summary>
	/// The PSX look goes on the arms only (the Left_Arm and Right_Arm meshes); the gun gets the same shader with the
	/// snapping and affine texturing off, so both are lit the same way in any map.
	/// </summary>
	Material ArmMaterial( SkinnedPart part, MaterialInfo info ) =>
		CrueltySquadWeapons.Arms.Contains( part.Node ) ? GetPsxMaterial( info ) : GetPsxMaterial( info, snapInWorld: false, plain: true );

	/// <summary>The arms with this weapon's meshes, skinned to the rig, with the weapon's animations.</summary>
	public Model GetWeaponViewModel( CrueltySquadWeaponInfo weapon, string name ) => CachedWeaponModel( $"{weapon.Id}_view", () =>
	{
		// A spinning part is drawn on its own (GetWeaponSpinModel), so it can turn.
		var parts = new HashSet<string>( weapon.Parts.Where( p => p != weapon.SpinPart ).Concat( CrueltySquadWeapons.Arms ) );
		var animations = new HashSet<string>( new[] { weapon.IdleAnimation, weapon.FireAnimation, weapon.CycleAnimation }.Where( a => a is not null ) );
		return SkinnedModels.Build( this, name, WeaponRig, p => parts.Contains( p.Node ) || (p.Node != weapon.SpinPart && weapon.HasPart( p )), animations, a => a == weapon.IdleAnimation, ArmMaterial );
	} );

	/// <summary>The rig's piece for a weapon's spinning part, in the space of the node it turns about.</summary>
	SkinnedPart[] SpinParts( CrueltySquadWeaponInfo weapon ) => weapon.SpinPart is null ? []
		: WeaponRig.Parts.Where( p => p.Node == weapon.SpinPart && p.AttachBone >= 0 && p.ParentTransform is not null ).ToArray();

	/// <summary>
	/// Where a weapon's spinning part turns: the bone it rides on and its pivot relative to that bone (s&box units and
	/// axes), or null if it has none.
	/// </summary>
	public (string Bone, Transform Offset)? GetWeaponSpinner( CrueltySquadWeaponInfo weapon )
	{
		var parts = SpinParts( weapon );
		if ( parts.Length == 0 )
			return null;
		var bone = WeaponRig.Bones[parts[0].AttachBone];
		var offset = PropModels.ToSbox( bone.Global ).ToLocal( PropModels.ToSbox( parts[0].ParentTransform.Value ) );
		return (bone.Name, offset);
	}

	/// <summary>A weapon's spinning part on its own, centred on its pivot (the node it turns about).</summary>
	public Model GetWeaponSpinModel( CrueltySquadWeaponInfo weapon, string name ) => CachedWeaponModel( $"{weapon.Id}_spin", () =>
	{
		var parts = SpinParts( weapon );
		if ( parts.Length == 0 )
			return null;

		var toPivot = GdMath.Inverse( parts[0].ParentTransform.Value );
		var geometry = new PropGeometry();
		foreach ( var p in parts )
		{
			geometry.Parts.Add( new PropPart
			{
				Material = p.Part.Material,
				Positions = p.Part.Positions.Select( v => GdMath.Apply( toPivot, v ) ).ToArray(),
				Normals = p.Part.Normals?.Select( n => GdMath.ApplyNormal( toPivot, n ) ).ToArray(),
				Uv = p.Part.Uv,
				Colors = p.Part.Colors,
				Indices = p.Part.Indices,
				Source = p.Part.Source,
			} );
		}
		return PropModels.Build( this, name, geometry, movable: false, Vector3.Zero, info => GetPsxMaterial( info, snapInWorld: false, plain: true ) );
	} );

	/// <summary>
	/// The weapon alone, posed as its idle animation holds it, turned to face s&box forward and centred: the
	/// dropped gun and the third-person model.
	/// </summary>
	public Model GetWeaponWorldModel( CrueltySquadWeaponInfo weapon, string name ) => CachedWeaponModel( $"{weapon.Id}_world", () =>
	{
		var rig = WeaponRig;
		var pose = PoseAt( rig, rig.Animations.FirstOrDefault( a => a.Name == weapon.IdleAnimation ), 0 );

		// The rig faces Godot +Z; turn it to face -Z, which is s&box forward.
		var turn = new GdTransform( new GdBasis( new( -1, 0, 0 ), new( 0, 1, 0 ), new( 0, 0, -1 ) ), new() );

		var geometry = new PropGeometry();
		foreach ( var skinned in rig.Parts.Where( p => weapon.HasPart( p ) ) )
		{
			var part = skinned.Part;
			var positions = new GdVector3[part.Positions.Length];
			var normals = part.Normals is null ? null : new GdVector3[part.Positions.Length];

			for ( var v = 0; v < positions.Length; v++ )
			{
				// Weapons ride on one bone each; blend all four influences anyway.
				var p = new GdVector3();
				var n = new GdVector3();
				for ( var k = 0; k < 4; k++ )
				{
					var w = skinned.Weights[v * 4 + k];
					if ( w <= 0 ) continue;
					var m = pose[skinned.Bones[v * 4 + k]];
					p = GdMath.Add( p, GdMath.Scale( GdMath.Apply( m, part.Positions[v] ), w ) );
					if ( normals is not null )
						n = GdMath.Add( n, GdMath.Scale( GdMath.Rotate( m.Basis, part.Normals[v] ), w ) );
				}

				positions[v] = GdMath.Apply( turn, p );
				if ( normals is not null )
					normals[v] = GdMath.ApplyNormal( turn, n );
			}

			geometry.Parts.Add( new PropPart
			{
				Material = part.Material,
				Positions = positions,
				Normals = normals,
				Uv = part.Uv,
				Colors = part.Colors,
				Indices = part.Indices,
				Source = part.Source,
			} );
		}

		if ( geometry.Parts.Count == 0 )
			return null;

		var all = geometry.Parts.SelectMany( p => p.Positions ).Select( PropModels.ToSbox ).ToList();
		var centre = BBox.FromPoints( all ).Center;
		return PropModels.Build( this, name, geometry, movable: true, centre );
	} );

	/// <summary>
	/// Per bone, the matrix moving a rest-posed vertex to where the animation has it at <paramref name="time"/>
	/// (posed global × rest global⁻¹), in scene space.
	/// </summary>
	/// <summary>
	/// The end of this gun's barrel in its idle pose, in the view model's space: the middle of its most forward points.
	/// The game hangs one muzzle flash at a fixed spot for every gun, which sits inside long barrels and in front of short
	/// ones; this puts the flash where the barrel actually ends.
	/// </summary>
	public Vector3? GetMuzzleTip( CrueltySquadWeaponInfo weapon )
	{
		try
		{
			var rig = WeaponRig;
			var pose = PoseAt( rig, rig.Animations.FirstOrDefault( a => a.Name == weapon.IdleAnimation ), 0 );
			var points = new List<GdVector3>();
			foreach ( var skinned in rig.Parts.Where( p => weapon.HasPart( p ) ) )
			{
				for ( var v = 0; v < skinned.Part.Positions.Length; v++ )
					points.Add( GdMath.Apply( pose[skinned.Bones[v * 4]], skinned.Part.Positions[v] ) );
			}

			if ( points.Count == 0 )
				return null;

			// The rig points down Godot +Z; take what lies within 1 cm of the front.
			var front = points.Max( p => p.Z );
			var tip = points.Where( p => p.Z > front - 0.01f ).ToList();
			return PropModels.ToSbox( new GdVector3( tip.Average( p => p.X ), tip.Average( p => p.Y ), front ) );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Cruelty Squad: muzzle of {weapon.Id}: {e.Message}" );
			return null;
		}
	}

	internal static GdTransform[] PoseAt( SkinnedGeometry rig, SkinnedAnimation animation, float time )
	{
		var posed = new GdTransform[rig.Bones.Count];
		var result = new GdTransform[rig.Bones.Count];

		for ( var b = 0; b < rig.Bones.Count; b++ )
		{
			var bone = rig.Bones[b];
			var local = animation is not null && animation.Tracks.TryGetValue( b, out var track ) ? GdMath.Multiply( bone.Rest, track.Sample( time ) ) : bone.Rest;
			posed[b] = bone.Parent >= 0 ? GdMath.Multiply( posed[bone.Parent], local ) : local;
			result[b] = GdMath.Multiply( posed[b], GdMath.Inverse( bone.Global ) );
		}

		return result;
	}
}
