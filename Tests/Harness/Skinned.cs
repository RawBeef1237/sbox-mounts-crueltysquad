using System;
using CrueltySquad.Godot;

/// <summary>Harness --skinned: assembles animated scenes and prints their skeleton, meshes and animations.</summary>
static class Skinned
{
	public static void Run( PckArchive pack, GodotCatalog catalog, IEnumerable<string> scenes )
	{
		var resources = new GodotResources( pack, catalog );
		foreach ( var scene in scenes )
		{
			var g = SkinnedAssembler.Assemble( resources, scene );
			Console.WriteLine( $"===== {scene}: {g.Bones.Count} bones, {g.Parts.Count} parts, {g.Animations.Count} animations, {g.Warnings.Count} warnings" );
			foreach ( var w in g.Warnings.Take( 15 ) ) Console.WriteLine( $"  ! {w}" );

			for ( var i = 0; i < g.Bones.Count; i++ )
			{
				var b = g.Bones[i];
				var used = g.Parts.Count( p => p.Bones.Where( ( x, k ) => p.Weights[k] > 0 ).Contains( i ) );
				if ( i < 80 ) Console.WriteLine( $"  bone {i,3} {b.Name,-24} parent {b.Parent,3}  at {Fmt( b.Global.Origin )}  used by {used}" );
			}

			foreach ( var part in g.Parts )
			{
				var p = part.Part;
				var min = new GdVector3( p.Positions.Min( v => v.X ), p.Positions.Min( v => v.Y ), p.Positions.Min( v => v.Z ) );
				var max = new GdVector3( p.Positions.Max( v => v.X ), p.Positions.Max( v => v.Y ), p.Positions.Max( v => v.Z ) );
				var bones = part.Bones.Where( ( x, k ) => part.Weights[k] > 0 ).Distinct().OrderBy( x => x ).ToList();
				Console.WriteLine( $"  part{(part.Visible ? " " : "-")}{part.Node,-20} {p.Positions.Length,5} verts  {Fmt( min )} .. {Fmt( max )}  bones [{string.Join( ",", bones.Take( 8 ) )}{(bones.Count > 8 ? ",…" : "")}]  tex {System.IO.Path.GetFileName( p.Material.AlbedoTexture ?? p.Material.Key )}  src {p.Source}" );
			}

			// Where each weapon's bone sits in its idle pose (weapon space: +Z forward from the camera pivot).
			foreach ( var (partName, animName) in new[] { ("Pistol", "Pistol_Idle"), ("SMG", "SMG_Idle"), ("Shotgun", "Shotgun_Idle"), ("AR", "AR_Idle"), ("Sniper", "Sniper_Idle"), ("MG3", "MG3_Idle"), ("Left_Arm", "Pistol_Idle") } )
			{
				var part = g.Parts.FirstOrDefault( p => p.Node == partName );
				var anim = g.Animations.FirstOrDefault( a => a.Name == animName );
				if ( part is null || anim is null ) continue;
				var posed = new GdTransform[g.Bones.Count];
				for ( var b = 0; b < g.Bones.Count; b++ )
				{
					var bone = g.Bones[b];
					var local = anim.Tracks.TryGetValue( b, out var track ) ? GdMath.Multiply( bone.Rest, track.Sample( 0 ) ) : bone.Rest;
					posed[b] = bone.Parent >= 0 ? GdMath.Multiply( posed[bone.Parent], local ) : local;
				}
				var pts = new List<GdVector3>();
				for ( var v = 0; v < part.Part.Positions.Length; v += 7 )
				{
					var bi = part.Bones[v * 4];
					var m = GdMath.Multiply( posed[bi], GdMath.Inverse( g.Bones[bi].Global ) );
					pts.Add( GdMath.Apply( m, part.Part.Positions[v] ) );
				}
				var min = new GdVector3( pts.Min( q => q.X ), pts.Min( q => q.Y ), pts.Min( q => q.Z ) );
				var max = new GdVector3( pts.Max( q => q.X ), pts.Max( q => q.Y ), pts.Max( q => q.Z ) );
				Console.WriteLine( $"  posed {partName,-10} in {animName,-14} {Fmt( min )} .. {Fmt( max )}" );
			}

			foreach ( var a in g.Animations )
				Console.WriteLine( $"  anim {a.Name,-24} {a.Length:0.00}s loop={a.Loop} tracks {a.Tracks.Count} keys {a.Tracks.Values.Sum( t => t.Times.Length )}" );
		}
	}

	static string Fmt( GdVector3 v ) => $"({v.X:0.00},{v.Y:0.00},{v.Z:0.00})";
}
