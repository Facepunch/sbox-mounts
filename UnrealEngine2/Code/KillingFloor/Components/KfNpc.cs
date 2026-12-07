using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.KillingFloor.Components;

/// <summary>
/// Base for Killing Floor NPCs built on the plain engine <see cref="BaseNpc"/> (the Zeds). Movement, senses and
/// schedules come from the engine; animation and sounds from the <see cref="KfNpcAnimator"/> beside it.
/// Survivors use the engine's combat NPC instead (<see cref="KfSurvivor"/>) and share the same animator.
/// </summary>
public abstract class KfNpc : BaseNpc
{
	[Property, Group( "Killing Floor" )] public string ClassName { get; set; }

	protected KfNpcAnimator Animator => _animator.IsValid() ? _animator : _animator = GetComponent<KfNpcAnimator>();
	KfNpcAnimator _animator;

	/// <summary>Plays a one-shot clip on every client: <c>attack</c>, <c>hit</c> or a special such as <c>rage</c>.</summary>
	protected void PlayGesture( string name ) => Animator?.PlayGesture( name );

	protected void PlaySoundEvent( SoundEvent sound ) => Animator?.PlaySound( sound );

	protected override void OnDamaged( IDamageable.DamageEvent e )
	{
		base.OnDamaged( e );
		Animator?.OnHurt( HitGesture( e ) );
	}

	/// <summary>Which hit reaction to play (see <see cref="KfNpcAnimator.OnHurt"/>).</summary>
	protected virtual string HitGesture( IDamageable.DamageEvent e ) => "hit";

	protected override void OnDeath( IDamageable.DeathEvent e )
	{
		Animator?.OnDied();
		base.OnDeath( e );
	}

	protected override GameObject CreateRagdoll() => KfNpcAnimator.FixRagdoll( base.CreateRagdoll() );
}
