using System;
using CrueltySquad.Godot;

namespace CrueltySquad;

/// <summary>A fixed prop's model without its billboards, and each billboard as its own model with its centre.</summary>
public sealed record FixedProp( Model Model, List<(Model Model, Vector3 Centre)> Billboards );

public sealed partial class CrueltySquadMount
{

	/// <summary>
	/// A prop that stays where it's placed, split for billboarding: the solid model (trunk and collision) and the
	/// billboard meshes (leaves), each built around its own centre so it can turn to face the camera. Null if the prop
	/// has no billboards, in which case the ordinary prop model is all there is.
	/// </summary>
	/// <remarks>
	/// Built fresh for every level load (the level shares them between instances through <paramref name="cache"/>), as
	/// the level's brush models are: models built at runtime don't outlive the scene they were made for, and a later
	/// load handed the old ones gets error models.
	/// </remarks>
	/// <param name="modelPrefix">
	/// What the models are named under: the level's own path, so a reload of the level asks it for them again
	/// (GodotLevelLoader.ResolveChild). Each is <c>{prefix}/fixed/{scene}.vmdl</c> or <c>{prefix}/billboardN/{scene}.vmdl</c>.
	/// </param>
	public FixedProp GetFixedProp( string scenePath, Dictionary<string, FixedProp> cache, string modelPrefix )
	{
		scenePath = GodotPath.Normalize( scenePath );
		if ( cache.TryGetValue( scenePath, out var cached ) )
			return cached;

		FixedProp result = null;
		try
		{
			var geometry = PropAssembler.Assemble( GodotFiles, scenePath );
			var billboards = geometry.Parts.Where( p => p.BillboardCenter is not null ).ToList();
			if ( billboards.Count > 0 )
			{
				var solid = new PropGeometry();
				solid.Parts.AddRange( geometry.Parts.Where( p => p.BillboardCenter is null ) );
				solid.Colliders.AddRange( geometry.Colliders );
				var model = solid.Parts.Count > 0 ? PropModels.Build( this, $"{modelPrefix}/fixed/{scenePath}.vmdl", solid, movable: false ) : null;

				var leaves = new List<(Model, Vector3)>();
				for ( var i = 0; i < billboards.Count; i++ )
				{
					var part = new PropGeometry();
					part.Parts.Add( billboards[i] );
					var centre = PropModels.ToSbox( billboards[i].BillboardCenter.Value );
					if ( PropModels.Build( this, $"{modelPrefix}/billboard{i}/{scenePath}.vmdl", part, movable: false, centre ) is { } leaf )
						leaves.Add( (leaf, centre) );
				}

				result = new FixedProp( model, leaves );
			}
		}
		catch ( Exception e )
		{
			Log.Warning( $"Cruelty Squad: prop {scenePath}: {e.Message}" );
		}

		cache[scenePath] = result;
		return result;
	}
}
