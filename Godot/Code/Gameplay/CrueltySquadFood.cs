using System;

namespace CrueltySquad;

/// <summary>
/// Food lying around the levels (Scripts/Berries.gd with healing on): using it heals the player by its amount, up to
/// their maximum, plays the game's health sound and eats it.
/// </summary>
public sealed class CrueltySquadFood : Component, Component.IPressable
{
	[Property] public float HealAmount { get; set; } = 5;
	[Property] public SoundEvent EatSound { get; set; }
	[Property] public string Verb { get; set; } = "Eat";

	bool IPressable.CanPress( IPressable.Event e ) => true;

	bool IPressable.Press( IPressable.Event e )
	{
		var eater = e.Source?.GameObject?.Root;
		if ( eater is null )
			return false;

		var body = eater.Components.GetAll<IDamageable>( FindMode.EverythingInSelfAndDescendants ).FirstOrDefault( d => d is not CrueltySquadBreakable );
		if ( body is null || body.Health <= 0 )
			return false;

		var max = body.MaxHealth > 0 ? body.MaxHealth : 100;
		body.Health = Math.Min( body.Health + HealAmount, Math.Max( max, body.Health ) );

		if ( EatSound is not null )
			Sound.Play( EatSound, WorldPosition );

		// The game's green screen flash, for whoever's view it is.
		if ( HealAmount > 0 && !eater.IsProxy )
			CrueltySquadHealthFlash.Flash( Scene );

		GameObject.Destroy();
		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => new IPressable.Tooltip( Verb, Verb == "Heal" ? "medical_services" : "restaurant", $"+{HealAmount:0} health", true, this );
}
