using System;

namespace CrueltySquad;

/// <summary>
/// Puts Cruelty Squad NPCs' deaths in Sandbox's kill feed. Sandbox only writes entries for NPCs built on the engine's
/// NPC base, so this calls its Feed component's NotifyKill itself (found through the type library, since it's
/// Sandbox's own code), the same way Sandbox does: attacker, weapon icon, damage tags (head, explosion) and victim.
/// Outside Sandbox, with no Feed in the scene, it does nothing.
/// </summary>
public static class CrueltySquadKillFeed
{
	static bool _warned;

	public static void Report( Scene scene, string victimName, GameObject attacker, GameObject weapon, string tags )
	{
		if ( scene is null || string.IsNullOrEmpty( victimName ) || Networking.IsClient )
			return;

		try
		{
			var type = TypeLibrary.GetType( "Feed" );
			var notify = type?.GetMethod( "NotifyKill" );
			if ( notify is null )
				return;

			var feed = scene.GetAllComponents<Component>().FirstOrDefault( c => c.GetType() == type.TargetType );
			if ( feed is null )
				return;

			var (name, steamId, attackerTags) = Describe( attacker );
			var icon = weapon.IsValid() ? weapon.Components.Get<BaseInventoryItem>( FindMode.EverythingInSelfAndDescendants )?.DisplayIcon : null;

			notify.Invoke( feed, [victimName, 0L, name, steamId, tags ?? "", attackerTags, "npc", icon] );
		}
		catch ( Exception e )
		{
			if ( !_warned )
			{
				_warned = true;
				Log.Warning( $"Cruelty Squad: couldn't add to the kill feed: {e.Message}" );
			}
		}
	}

	/// <summary>Who did it, as the feed wants it: a player by their name and Steam id, an NPC by its name, tagged "npc".</summary>
	static (string Name, long SteamId, string Tags) Describe( GameObject attacker )
	{
		if ( !attacker.IsValid() )
			return (null, 0, "");

		var root = attacker.Root;
		if ( root.Components.Get<PlayerController>( FindMode.EverythingInSelfAndDescendants ) is not null )
		{
			var owner = root.Network.Owner;
			return (owner?.DisplayName ?? root.Name, (long)(owner?.SteamId ?? default), "");
		}

		if ( root.Components.Get<CrueltySquadNpc>( FindMode.EverythingInSelfAndDescendants ) is { } ours )
			return (ours.DisplayName, 0, "npc");

		if ( root.Components.Get<Sandbox.Npcs.BaseNpc>( FindMode.EverythingInSelfAndDescendants ) is { } npc )
			return (npc.DisplayName, 0, "npc");

		return (null, 0, "");
	}
}
