namespace CrueltySquad;

/// <summary>
/// weapon_pickup_new.gd's player_use(): using a gun on the ground when you already carry one like it empties its
/// rounds into your reserve instead of picking it up. Otherwise it hands over to the gun's own pickup.
/// </summary>
public sealed class CrueltySquadGunAmmo : Component, Component.IPressable
{
	[Property] public CrueltySquadWeapon Gun { get; set; }

	CrueltySquadWeapon Carried( IPressable.Event e )
	{
		var root = e.Source?.GameObject?.Root;
		if ( root is null || !Gun.IsValid() || Gun.Owner.IsValid() )
			return null;

		// One like it in the presser's inventory, drawn or holstered.
		return root.Components.GetAll<CrueltySquadWeapon>( FindMode.EverythingInSelfAndDescendants )
			.FirstOrDefault( w => w != Gun && w.WeaponId == Gun.WeaponId && w.Owner.IsValid() );
	}

	IPressable Pickup => Gun as IPressable;

	public bool CanPress( IPressable.Event e ) =>
		Carried( e ) is not null ? Gun.Clip1 > 0 : Pickup?.CanPress( e ) ?? false;

	public bool Press( IPressable.Event e )
	{
		var mine = Carried( e );
		if ( mine is null )
			return Pickup?.Press( e ) ?? false;

		var rounds = Gun.Clip1;
		if ( rounds <= 0 || mine.PrimaryAmmoType is null )
			return false;

		var inventory = e.Source.GameObject.Root.Components.Get<BaseInventoryComponent>( FindMode.EverythingInSelfAndDescendants );
		if ( inventory is null )
			return false;

		var before = inventory.GetAmmo( mine.PrimaryAmmoType );
		inventory.GiveAmmo( mine.PrimaryAmmoType, rounds );
		var taken = inventory.GetAmmo( mine.PrimaryAmmoType ) - before;
		if ( taken <= 0 )
			return false;

		Gun.Clip1 -= taken;
		return true;
	}

	public IPressable.Tooltip? GetTooltip( IPressable.Event e )
	{
		if ( Carried( e ) is null )
			return Pickup?.GetTooltip( e );

		return new IPressable.Tooltip( "Take ammo", "inventory_2", $"{Gun.Clip1} rounds", true, this );
	}
}
