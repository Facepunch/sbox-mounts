using GoldSrc.HalfLife;

namespace GoldSrc.CrackLifeAnniversary;

[Title( "Rune Scimitar" ), Category( "Crack-Life: Anniversary" )]
[WeaponPickup( "runescimitar", null, 0, WeaponBucket.Melee, 2, ClassName = "scimitar", SelectionBucket = 0, Mount = "clanniversary" )]
public sealed class RuneScimitar : CrowbarWeapon
{
	TimeUntil? _retry, _decalDelay;
	Vector3 _decalPosition, _decalNormal;

	internal override string WorldModelPath => "models/p_crowbar.mdl";

	internal override void Configure()
	{
		UsesAmmo = UsesClips = false;
		HoldType = WeaponHolds.Melee;
		PrimaryAutomatic = true;
		PrimaryDelay = 0.4f;
		AttackDamageTags = ["slash"];
		Ballistics = new() { Damage = 80, Range = 32, Radius = 0 };
	}

	public override bool CanSecondaryAttack() => false;
	public override void PrimaryAttack() => Swing( first: true );

	void Swing( bool first )
	{
		var hit = TraceSwing( AimRay );
		var shot = new ShotEffect( hit.EndPosition, hit.Hit, hit.Normal, hit.GameObject, hit.Surface, NoEvents: !first );
		if ( hit.Hit )
		{
			var roll = Game.Random.Int( 0, 32 );
			ShootBullet( hit, roll * (Ballistics.Damage / 32), 0, hitboxTags: false );
			if ( HitFlesh( shot ) )
				ShowDamage( hit.EndPosition + Vector3.Up * 20, roll );
			SetNextPrimaryFire( PrimaryDelay );
		}
		else if ( first )
		{
			_retry = 0.1f;
		}
		else return;

		ShootEffects( shot );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void ShowDamage( Vector3 position, int roll )
	{
		if ( Application.IsDedicatedServer ||
			ContentMount?.GetIndexedSpriteFrames( roll == 0 ? "osrs_dmg0" : "osrs_dmgs" ) is not { Length: > 0 } frames ) return;

		var sprite = frames[System.Math.Clamp( roll - 1, 0, frames.Length - 1 )];
		var texture = sprite.Animations[0].Frames[0].Texture;
		var splat = new GameObject( false, "Rune Scimitar hitsplat" ) { NetworkMode = NetworkMode.Never, WorldPosition = position };
		var renderer = splat.AddComponent<SpriteRenderer>();
		renderer.Sprite = sprite;
		renderer.Size = new Vector2( texture.Width, texture.Height );
		splat.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 1;
		splat.Enabled = true;
	}

	protected override void Think()
	{
		base.Think();
		if ( _retry is not { } retry || retry > 0 ) return;
		_retry = null;
		Swing( first: false );
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		PostWeaponEvent( WeaponEvents.Attack );
		if ( Application.IsDedicatedServer ) return;

		ViewModel?.GetComponent<StudioWeaponView>()?.Play( "attack1" );
		if ( !shot.NoEvents ) PlaySample( "weapons/cbar_miss1.wav" );
		if ( !shot.Hit ) return;

		if ( HitFlesh( shot ) )
		{
			PlaySample( "weapons/scimitar_hitbod.wav" );
			return;
		}

		PlaySample( "weapons/scimitar_hitwall.wav" );
		_decalPosition = shot.HitPosition;
		_decalNormal = shot.Normal;
		_decalDelay = 0.2f;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _decalDelay is not { } delay || delay > 0 ) return;
		_decalDelay = null;
		ImpactDecal.Place( _decalPosition, _decalNormal, $"shot{Game.Random.Int( 1, 5 )}", 10, ContentMount );
	}

	protected override void OnHolstered()
	{
		_retry = _decalDelay = null;
		base.OnHolstered();
	}
}
