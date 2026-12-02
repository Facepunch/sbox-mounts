using System;
using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "Fists" ), Category( "Brutal Half-Life" )]
[WeaponPickup( "squeak", null, 0, WeaponBucket.Melee, 1, ClassName = "fists", PickupModel = "w_weapon", SelectionBucket = 0, Weight = 0, Mount = "bhl" )]
public sealed class Fists : CrowbarWeapon
{
	static readonly TagSet HeadcrabDamageTags = ["club"];

	bool _nextRight;
	TimeUntil? _retry;
	bool _retryRight;
	SkinnedModelRenderer _arms;
	bool _showSuit;

	bool HasSuit => Owner?.GetComponent<Maps.HevSuit>().IsValid() == true;
	bool Submerged => Owner.IsValid() && WaterBody.Find( Scene, Owner.EyePosition ).IsValid();
	internal override string DeploySequence => "FISTS_DEPLOY";
	internal override (string Name, float? Delay) IdleAnimation =>
		Game.Random.Int( 0, 99 ) < 10 ? (HasSuit ? "FISTS_HEVIDLE1" : "FISTS_LONGIDLE", 3.8f) : ("FISTS_IDLE", 2f);

	internal override bool UsesViewSequence( string name ) => name.StartsWith( "FISTS_", StringComparison.Ordinal );

	internal override void Configure()
	{
		HoldType = WeaponHolds.Fists;
		Handedness = WeaponHandedness.Both;
		UsesAmmo = UsesClips = false;
		PrimaryDelay = 0.38f;
		DeployTime = 9f / 30f;
		AttackDamageTags = ["bullet", "nevergib"];
		Ballistics = new() { Damage = 10f / 1.5f, Range = 32, Radius = 0 };
	}

	internal override void PosePickup( SkinnedModelRenderer renderer ) => renderer.SetBodyGroup( "weapon", 5 );

	protected override void CreateWorldModel() { }

	protected override void CreateViewModel()
	{
		base.CreateViewModel();
		_arms = ViewModel?.GetComponent<SkinnedModelRenderer>();
		PoseArms( HasSuit );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !_arms.IsValid() ) return;
		var suit = HasSuit;
		if ( suit != _showSuit ) PoseArms( suit );
	}

	void PoseArms( bool suited )
	{
		_showSuit = suited;
		if ( !_arms.IsValid() ) return;
		_arms.SetBodyGroup( "arms", suited ? 1 : 0 );
		_arms.SetBodyGroup( "leg", suited ? 1 : 0 );
	}

	protected override void OnHolstered()
	{
		_retry = null;
		_arms = null;
		base.OnHolstered();
	}

	public override bool CanSecondaryAttack() => false;
	protected override bool WantsSecondaryAttack() => false;

	public override void PrimaryAttack()
	{
		var right = _nextRight;
		_nextRight = !right;
		Punch( right, false );
	}

	protected override void Think()
	{
		base.Think();
		if ( _retry is not { } retry || retry > 0 ) return;
		_retry = null;
		Punch( _retryRight, true );
	}

	void Punch( bool right, bool retry )
	{
		var hit = TraceSwing( AimRay );
		if ( retry && !hit.Hit ) return;
		var submerged = Submerged;
		if ( hit.Hit )
		{
			var headcrab = hit.GameObject?.GetComponentInParent<Npc>()?.Definition?.ClassName == "monster_headcrab";
			ShootBullet( hit, Ballistics.Damage, 0, headcrab ? HeadcrabDamageTags : null, hitboxTags: false );
			SetNextFire( submerged ? 0.27f : 0.22f );
		}
		else
		{
			SetNextFire( submerged ? 0.45f : PrimaryDelay );
			_retryRight = right;
			_retry = 0.1f;
		}

		PresentPunch( [new ShotEffect( hit.EndPosition, hit.Hit, hit.Normal, hit.GameObject, hit.Surface )], right, submerged );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void PresentPunch( ShotEffect[] impact, bool right, bool submerged )
	{
		PostWeaponEvent( WeaponEvents.Attack );
		if ( Application.IsDedicatedServer || impact.Length != 1 ) return;
		var hit = impact[0];
		var hand = right ? "RIGHT" : "LEFT";
		var outcome = hit.Hit ? "_HIT" : "";
		var water = submerged ? "_UW" : "";
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( $"FISTS_FIRE_{hand}{outcome}{water}", idleAfter: 2f );

		if ( hit.Hit )
		{
			var sample = HitFlesh( hit ) || hit.HitObject?.GetComponentInParent<CorpseDamage>() is not null
				? $"weapons/cbar_hitbod{Game.Random.Int( 1, 2 )}.wav"
				: "zombie/claw_strike3.wav";
			PlaySample( sample );
		}
		else if ( !submerged )
		{
			PlaySample( "items/detonable.wav", Game.Random.Float( 0.2f, 0.6f ), Game.Random.Int( 120, 140 ) / 100f, attenuation: 0.8f );
		}
	}
}
