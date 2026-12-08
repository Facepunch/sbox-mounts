using GoldSrc.HalfLife;
using GoldSrc.Maps;
using Sandbox.Npcs;

namespace GoldSrc.CryOfFear;

public abstract partial class IronSightWeapon
{
	const float ButtStrikeDelay = 0.23f;
	const float ButtStrikeRecovery = 1;
	const float ButtStrikeRadius = 40;
	const float ButtStrikeDamage = 3;

	TimeUntil _nextButtStrike;
	TimeUntil? _buttStrikeAt;

	protected bool ButtStrikeOnCooldown => _nextButtStrike > 0;
	protected virtual bool ButtStrikeAllowed => true;
	protected virtual string ButtStrikeSequence => "melee";

	protected virtual bool HasRifleStock => false;
	protected virtual bool WantsButtStrike() => Input.Down( "use" ) && Input.Pressed( "attack2" );

	[Rpc.Host( NetFlags.OwnerOnly )]
	void BeginButtStrike()
	{
		if ( !HasRifleStock || !IsActive || !Owner.IsValid() || IsReloading || Zoomed || NextPrimaryFire > 0 || NextSecondaryFire > 0 ||
			_nextButtStrike > 0 || !ButtStrikeAllowed ) return;

		_nextButtStrike = ButtStrikeRecovery;
		_buttStrikeAt = ButtStrikeDelay;
		PlayButtStrike();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayButtStrike()
	{
		PostWeaponEvent( WeaponEvents.Attack );
		if ( IsProxy ) return;
		SetNextFire( ButtStrikeRecovery );
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( ButtStrikeSequence, idleAfter: ButtStrikeRecovery );
	}

	void UpdateRifleStock()
	{
		if ( !Networking.IsHost || _buttStrikeAt is not { } delay || delay > 0 ) return;
		_buttStrikeAt = null;
		if ( !IsActive || !Owner.IsValid() || MapState.PlayerVitals( Owner ) is not { Health: > 0 } ) return;

		var origin = Owner.EyePosition;
		ContentMount?.NpcAudio.Emit( "weapons/melee_swing.wav", origin, attenuation: 0.8f );
		// The original rifle stock searches living actors around the player's weapon position.
		var targets = Scene.FindInPhysics( new Sphere( origin, ButtStrikeRadius ) )
			.Select( HitActor ).OfType<Component>().Distinct().ToArray();
		foreach ( var target in targets )
		{
			if ( !target.IsValid() || target.GameObject.Root == Owner.GameObject.Root ||
				target is not Component.IDamageable { Health: > 0 } victim ) continue;
			var point = target.GameObject.GetBounds().Center;
			var hit = new DamageInfo { Attacker = Owner.GameObject, Weapon = GameObject, Damage = ButtStrikeDamage, Origin = origin, Position = point };
			hit.Tags.Add( "club" );
			hit.Tags.Add( "nevergib" );
			victim.OnDamage( hit );
			ContentMount?.NpcAudio.Emit( "weapons/melee_hit.wav", point, attenuation: 0.8f );
		}
	}

	static Component.IDamageable HitActor( GameObject obj ) =>
		obj.GetComponentInParent<PlayerController>() is { } player ? MapState.PlayerVitals( player ) : obj.GetComponentInParent<BaseNpc>();

}
