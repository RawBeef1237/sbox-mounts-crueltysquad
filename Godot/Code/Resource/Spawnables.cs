using System;
using CrueltySquad.Godot;

namespace CrueltySquad;

public sealed partial class CrueltySquadMount
{
	/// <summary>weapon.gd's W_NAMES: each gun's ammunition, by weapon index.</summary>
	static readonly string[] AmmoNames =
	[
		"10x25mm Subsonic", "9x19mm Corporate", "Animal Tranquilizer", null, "12 Gauge Flechette", "125mm HEAT", "20x124mm AP",
		"4.73×33mm Caseless", "9x19mm Goreforce", ".38 Suspicious", "50mm Flesh Eater Grenade", "7.62×51mm DU", "12 Gauge Super Auto",
		"7.62x51mm Executive", "Null", "4.5×26mm MCR", "null", "null", ".22 SR", "5.45×39mm Abyss", "7.62mm Rancid", "5.56×45mm Sabot",
		"DNA Scrambler", null, "Fuel", "7.62×39mm Financial", "1x45mm Depleted Uranium Nail", "12 Gauge Shockforce", "Thrngnrngnrxnon",
	];

	public static string AmmoPath( CrueltySquadWeaponInfo weapon ) => $"ammo/{weapon.Id}.ammo";

	/// <summary>The health items for the spawn menu: (scene, title, health, verb).</summary>
	public static readonly (string Scene, string Title, float Health, string Verb)[] HealthItems =
	[
		("Entities/Physics_Objects/pizzaslice.tscn", "Pizza Slice", 5, "Eat"),
		("Entities/Physics_Objects/chips1.tscn", "Chips", 5, "Eat"),
		("Entities/Physics_Objects/can1.tscn", "Can", 5, "Drink"),
		("Entities/Objects/Health_Kit_S.tscn", "Health Kit (Small)", 25, "Heal"),
		("Entities/Objects/Health_Kit_M.tscn", "Health Kit", 50, "Heal"),
		("Entities/Objects/Health_Kit_L.tscn", "Health Kit (Large)", 100, "Heal"),
	];

	static string ItemName( string scene ) => System.IO.Path.GetFileNameWithoutExtension( scene ).ToLowerInvariant();

	/// <summary>"E_Cop_Shotgun" → "Cop Shotgun".</summary>
	internal static string NpcTitle( string scene )
	{
		var name = System.IO.Path.GetFileNameWithoutExtension( scene );
		if ( name.StartsWith( "E_", StringComparison.OrdinalIgnoreCase ) )
			name = name[2..];
		else if ( name.StartsWith( "Obj_", StringComparison.OrdinalIgnoreCase ) )
			name = name[4..] + " (Target)";
		return name.Replace( '_', ' ' );
	}

	void RegisterSpawnables( MountContext context, ref int npcs, ref int items )
	{
		// Every gun keeps its own reserve, as weapon.gd's ammo[] does, up to its MAX_AMMO.
		foreach ( var weapon in CrueltySquadWeapons.All )
			context.Add( ResourceType.GameResource, AmmoPath( weapon ), new AmmoLoader( weapon, weapon.Index < AmmoNames.Length ? AmmoNames[weapon.Index] : weapon.Title ) );

		foreach ( var scene in NpcScenes )
		{
			var prefab = new NpcPrefabLoader( scene, NpcTitle( scene ) );
			prefab.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, $"npcs/{System.IO.Path.GetFileNameWithoutExtension( scene ).ToLowerInvariant()}.prefab", prefab );
			npcs++;
		}

		foreach ( var (scene, title, health, verb) in HealthItems )
		{
			if ( GodotFiles.Load( scene ) is null )
				continue;
			context.Add( ResourceType.Model, $"items/{ItemName( scene )}.vmdl", new GibModelLoader( scene ) );
			var prefab = new HealthItemPrefabLoader( scene, title, health, verb );
			prefab.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, $"items/{ItemName( scene )}.prefab", prefab );
			items++;
		}
	}

	public BaseAmmoResource GetAmmo( CrueltySquadWeaponInfo weapon ) =>
		GameResource.Load<BaseAmmoResource>( $"mount://{Ident}/{AmmoPath( weapon )}" );
}

sealed class AmmoLoader( CrueltySquadWeaponInfo weapon, string title ) : ResourceLoader<CrueltySquadMount>
{
	protected override object Load() => new BaseAmmoResource
	{
		Title = title,
		MaxReserve = Math.Max( weapon.MaxAmmo, weapon.Magazine ),
	};
}

/// <summary>An enemy or civilian for the spawn menu: the same as the levels place, standing where it's put.</summary>
sealed class NpcPrefabLoader( string scenePath, string title ) : ResourceLoader<CrueltySquadMount>
{
	PrefabFile _prefab;

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path )
			.WithMetadata( "Title", title )
			.WithMetadata( "Group", $"{Host.Title} NPCs" )
			.WithMetadata( "PreviewModel", $"mount://{Host.Ident}/{CrueltySquadMount.NpcModelPath( scenePath )}" );

		using ( builder.Scope() )
		{
			var root = new GameObject( false, title );
			root.Scene.Enabled = false;
			root.NetworkMode = NetworkMode.Object;
			if ( !Host.BuildNpc( root, scenePath, null ) )
				throw new InvalidOperationException( $"{scenePath}: can't build the NPC." );

			// BuildNpc lowers the body to stand on the origin it was given; the prefab's origin is its feet.
			root.WorldPosition = Vector3.Zero;
			root.Enabled = true;
		}

		_prefab = builder.Create() ?? throw new InvalidOperationException( $"{Path}: could not create the prefab." );
		return _prefab;
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}
}

/// <summary>Food and health kits for the spawn menu: physical, and used to heal (Berries.gd / Pickup.gd's health).</summary>
sealed class HealthItemPrefabLoader( string scenePath, string title, float health, string verb ) : ResourceLoader<CrueltySquadMount>
{
	PrefabFile _prefab;

	protected override object Load()
	{
		var modelPath = $"mount://{Host.Ident}/items/{System.IO.Path.GetFileNameWithoutExtension( scenePath ).ToLowerInvariant()}.vmdl";
		var builder = new PrefabBuilder().WithName( Path )
			.WithMetadata( "Title", title )
			.WithMetadata( "Group", $"{Host.Title} Items" )
			.WithMetadata( "PreviewModel", modelPath );

		using ( builder.Scope() )
		{
			var root = new GameObject( false, title );
			root.Scene.Enabled = false;
			root.NetworkMode = NetworkMode.Object;
			var model = Model.Load( modelPath );
			root.AddComponent<ModelRenderer>().Model = model;
			root.AddComponent<ModelCollider>().Model = model;
			root.AddComponent<Rigidbody>().StartAsleep = false;

			var item = root.AddComponent<CrueltySquadFood>();
			item.HealAmount = health;
			item.Verb = verb;
			item.EatSound = Host.GetSoundEvent( "Sfx/UI/implant_unequip.wav", MathF.Pow( 10, 1f / 20 ), 0.75f, 0 );
			root.Enabled = true;
		}

		_prefab = builder.Create() ?? throw new InvalidOperationException( $"{Path}: could not create the prefab." );
		return _prefab;
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}
}
