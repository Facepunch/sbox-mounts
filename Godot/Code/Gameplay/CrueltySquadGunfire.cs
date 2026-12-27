using System;

namespace CrueltySquad;

/// <summary>
/// Hears guns that aren't the game's own (Sandbox's, or another mount's), so Cruelty Squad's NPCs react to them as they do
/// to a loud gun of theirs. The engine posts every shot to the components on the gun, on every peer; this sits there and
/// passes it on. It's put on each gun in the scene while there's an NPC about, and is never saved or networked.
/// </summary>
public sealed class CrueltySquadGunfire : Component, BaseCombatWeapon.IEvents
{
	const float Inch = 39.3701f;

	/// <summary>weapon.gd's Alert area: 20.7 m round, on about the same floor.</summary>
	public const float AlertRadius = 20.68f * Inch;
	public const float AlertHeight = 1.37f * Inch;

	static RealTimeSince _sinceLooked = 1;
	RealTimeSince _sinceHeard = 1;

	/// <summary>Puts an ear on any gun that hasn't one, ten times a second (called by every NPC, every frame).</summary>
	public static void Update( Scene scene )
	{
		if ( _sinceLooked < 0.1f || !scene.IsValid() || scene.IsEditor )
			return;
		_sinceLooked = 0;

		foreach ( var weapon in scene.GetAllComponents<BaseCombatWeapon>().ToArray() )
		{
			// What takes no ammunition is a tool or something to hit people with.
			if ( weapon is CrueltySquadWeapon || !weapon.UsesAmmo || weapon.GetComponent<CrueltySquadGunfire>( true ).IsValid() )
				continue;
			var ear = weapon.AddComponent<CrueltySquadGunfire>();
			ear.Flags |= ComponentFlags.Hidden | ComponentFlags.NotSaved | ComponentFlags.NotNetworked | ComponentFlags.NotCloned;
		}
	}

	void BaseCombatWeapon.IEvents.OnWeaponEvent( BaseCombatWeapon weapon, string name )
	{
		if ( name != WeaponEvents.Attack || !weapon.IsValid() || _sinceHeard < 0.1f )
			return;
		_sinceHeard = 0;

		// From the feet of whoever's holding it, like the NPCs' own positions; from the gun if nobody is.
		var from = weapon.Owner is { } owner && owner.IsValid() ? owner.WorldPosition
			: weapon.IsHeld ? weapon.GameObject.Root.WorldPosition : weapon.WorldPosition;
		CrueltySquadNpc.AlertAround( from, AlertRadius, AlertHeight );
	}
}
