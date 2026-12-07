using Sandbox;

namespace UnrealEngine2.KillingFloor.Components;

/// <summary>
/// Scales the damage Killing Floor weapons do to anything that isn't a Zed (<c>killingfloor_player_damage_scale</c>):
/// players, survivors and other games' NPCs. KF's numbers are made for Zeds with 130 to several thousand health, so a
/// KF gun kills a 100-health Sandbox player in a hit or two. Zeds always take KF's own damage.
/// <para>
/// It listens to every hit in the scene (<see cref="Component.IDamageable.IEvents"/>), so it covers bullets, pellets,
/// melee, projectiles and blasts alike. A hit counts as a KF weapon's when its <see cref="DamageInfo.Weapon"/> is, or
/// is inside, a <see cref="KfWeapon"/>. Projectiles carry the weapon that fired them.
/// </para>
/// </summary>
public sealed class KfPlayerDamageScale : GameObjectSystem<KfPlayerDamageScale>, Component.IDamageable.IEvents
{
	public const string Variable = "killingfloor_player_damage_scale";

	[ConVar( Variable, ConVarFlags.Server | ConVarFlags.Replicated, Min = 0, Max = 10,
		Help = "Multiplies the damage Killing Floor weapons do to players and other non-Zed targets. 1 keeps KF's damage." )]
	public static float Scale { get; set; } = 1;

	public KfPlayerDamageScale( Scene scene ) : base( scene ) { }

	void Component.IDamageable.IEvents.OnDamaging( Component.IDamageable.DamageEvent e )
	{
		if ( Scale == 1 || e.Cancelled || !e.Victim.IsValid() ) return;
		if ( e.Victim.GetComponentInParent<KfZed>( true ).IsValid() ) return;
		if ( e.DamageInfo?.Weapon is not { } weapon || !weapon.IsValid() || !weapon.GetComponentInParent<KfWeapon>( true ).IsValid() ) return;
		e.AcceptedDamage *= Scale;
	}
}
