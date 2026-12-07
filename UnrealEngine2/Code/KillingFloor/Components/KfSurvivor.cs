using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.KillingFloor.Components;

/// <summary>
/// A Killing Floor player character as a friendly soldier. It is the engine's combat NPC (<see cref="BaseCombatNpc"/>,
/// the same AI as the Sandbox game's rebel `CombatNpc`) in the <see cref="Factions.Ally"/> faction, so it fights Zeds
/// with no extra setup:
/// <list type="bullet">
/// <item>it searches for, engages and fires bursts at hostiles, then holds its post;</item>
/// <item>press Use on it to have it follow you (again to stop);</item>
/// <item>its gun is <see cref="BaseCombatNpc.Weapon"/>, a KF weapon prefab (the 9mm by default; change it on the prefab
/// or with <see cref="BaseCombatNpc.WeaponChoices"/>). The weapon's KF third-person mesh goes on KF's own
/// <c>WeaponR_Bone</c> (see <see cref="KfWeapon"/>).</item>
/// </list>
/// Animation and sounds come from the <see cref="KfNpcAnimator"/> beside it.
/// </summary>
[Title( "Killing Floor Survivor" )]
[Category( "Killing Floor" )]
[Icon( "person" )]
public sealed class KfSurvivor : BaseCombatNpc, Component.IPressable
{
	public KfSurvivor()
	{
		Faction = Factions.Ally;
	}

	[Property, Group( "Killing Floor" )] public string ClassName { get; set; }

	KfNpcAnimator Animator => _animator.IsValid() ? _animator : _animator = GetComponent<KfNpcAnimator>();
	KfNpcAnimator _animator;

	protected override void OnDamaged( IDamageable.DamageEvent e )
	{
		base.OnDamaged( e );
		Animator?.OnHurt();
	}

	protected override void OnDeath( IDamageable.DeathEvent e )
	{
		Animator?.OnDied();
		base.OnDeath( e );
	}

	protected override GameObject CreateRagdoll() => KfNpcAnimator.FixRagdoll( base.CreateRagdoll() );

	// Press to follow, as the Sandbox game's CombatNpc does for a friendly soldier.
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => Faction != Factions.Ally ? null
		: Leader.IsValid() ? new IPressable.Tooltip( "#npc.action.stop_following", "person_off", null )
		: new IPressable.Tooltip( "#npc.action.follow", "follow_the_signs", null );

	bool IPressable.CanPress( IPressable.Event e ) => Faction == Factions.Ally;

	bool IPressable.Press( IPressable.Event e )
	{
		ToggleFollow( e.Source.GameObject );
		return true;
	}

	[Rpc.Host]
	void ToggleFollow( GameObject presser )
	{
		if ( Faction != Factions.Ally || !presser.IsValid() ) return;
		var player = presser.Root.GetComponent<PlayerController>();
		if ( !player.IsValid() ) return;
		// Only for yourself.
		if ( Rpc.Caller is not null && player.Network.Owner != Rpc.Caller ) return;
		Leader = Leader == player.GameObject ? null : player.GameObject;
	}
}
