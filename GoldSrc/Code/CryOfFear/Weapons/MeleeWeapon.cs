using System;
using GoldSrc.HalfLife;

namespace GoldSrc.CryOfFear;

[Hide]
public abstract class MeleeWeapon : CrowbarWeapon
{
	readonly record struct Swing( TimeUntil ContactAt, float Range, float Damage, Action<bool> OnContact );
	Swing? _strike;

	internal abstract float StrikeDelay { get; }
	internal abstract Angles StrikePunch { get; }
	internal virtual bool SwingSoundAtImpact => true;
	internal virtual bool MarksWalls => false;
	internal virtual float ImpactPitch => 1;
	internal virtual string SwingSample => Sample( "swing" );

	internal virtual string ImpactSample( bool flesh ) =>
		Sample( $"hit{(flesh ? "body" : "wall")}{Game.Random.Int( 1, 2 )}" );

	string Sample( string action ) => $"weapons/{Definition.Model}/{Definition.Model}_{action}.wav";

	internal override void Configure()
	{
		UsesAmmo = UsesClips = false;
		PrimaryAutomatic = true;
		Handedness = WeaponHandedness.Right;
		DeployTime = 29f / 30;
		AttackDamageTags = ["club", "nevergib"];
	}

	public override bool CanPrimaryAttack() => _strike is null && base.CanPrimaryAttack();

	protected void BeginSwing( string sequence, float damage, float idleAfter ) =>
		BeginSwing( sequence, damage, idleAfter, StrikeDelay, Ballistics.Range, null );

	protected void BeginSwing( string sequence, float damage, float idleAfter, float delay, float range, Action<bool> onContact )
	{
		if ( _strike is not null ) return;
		_strike = new Swing( delay, range, damage, onContact );
		ShowSwing( sequence, idleAfter, onContact is null && !SwingSoundAtImpact );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void ShowSwing( string sequence, float idleAfter, bool playSound )
	{
		PostWeaponEvent( WeaponEvents.Attack );
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( sequence, idleAfter: idleAfter );
		if ( playSound && SwingSample is { } sample ) PlaySample( sample );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _strike is not { } swing || swing.ContactAt > 0 ) return;
		_strike = null;
		if ( IsProxy || !IsActive || !IsHeld ) return;

		var hit = TraceMelee( AimRay, swing.Range );
		if ( hit.Hit ) ShootBullet( hit, swing.Damage, 0, hitboxTags: false );
		if ( swing.OnContact is { } contact )
		{
			contact( hit.Hit );
			return;
		}
		if ( StrikePunch != default && Owner is { ThirdPerson: false } ) MeleeViewPunch.Apply( Scene.Camera, StrikePunch );
		ShootEffects( new ShotEffect( hit.EndPosition, hit.Hit, hit.Normal, hit.GameObject, hit.Surface ) );
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( SwingSoundAtImpact && SwingSample is { } sample ) PlaySample( sample );
		if ( !shot.Hit ) return;

		var flesh = HitFlesh( shot );
		PlaySample( ImpactSample( flesh ), pitch: ImpactPitch );
		if ( !flesh && MarksWalls )
			ImpactDecal.Place( shot.HitPosition, shot.Normal, $"shot{Game.Random.Int( 1, 5 )}", 10, ContentMount );
	}

	protected override void OnHolstered()
	{
		_strike = null;
		base.OnHolstered();
	}
}
