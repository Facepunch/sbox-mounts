using GoldSrc.HalfLife;

namespace GoldSrc.OpposingForce;

[Hide]
public abstract class OpposingForceMelee : CrowbarWeapon
{
	private TimeUntil? _retry, _decalDelay;
	private Vector3 _decalPoint, _decalNormal;

	protected abstract float StrikeDamage { get; }

	internal override void Configure()
	{
		HoldType = WeaponHolds.Melee;
		UsesAmmo = UsesClips = false;
		AttackDamageTags = ["club"];
		Ballistics = new() { Damage = StrikeDamage, Range = 32, Radius = 0 };
	}

	public override void PrimaryAttack()
	{
		var hit = TraceSwing( AimRay );
		PrimaryStrike( hit );
		if ( !hit.Hit ) _retry = 0.1f;
	}

	protected abstract void PrimaryStrike( SceneTraceResult hit );

	protected void CancelRetry() => _retry = null;

	protected override void Think()
	{
		base.Think();
		if ( _retry is not { } pending || pending > 0 ) return;
		_retry = null;
		var hit = TraceSwing( AimRay );
		if ( hit.Hit ) PrimaryStrike( hit );
	}

	protected static bool StruckFlesh( SceneTraceResult hit ) =>
		hit.GameObject?.GetComponentInParent<PlayerController>() is not null ||
		HitFlesh( new ShotEffect( hit.EndPosition, hit.Hit, hit.Normal, hit.GameObject, hit.Surface ) );

	protected void ResolveStrike( SceneTraceResult hit, float damage, string sequence, string sample, float decalDelay, TagSet tags = null, float recoil = 0 )
	{
		var worldHit = hit.Hit && !StruckFlesh( hit );
		if ( hit.Hit ) ShootBullet( hit, damage, 0, tags, hitboxTags: false );

		var mount = ContentMount;
		var material = worldHit && mount is not null ? mount.GetMaterialType( hit.Surface ) : 'F';
		PlayStrike( sequence, sample, hit.EndPosition, hit.Normal, worldHit, (int)material, decalDelay, recoil );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	private void PlayStrike( string sequence, string sample, Vector3 position, Vector3 normal, bool worldHit, int material, float decalDelay, float recoil )
	{
		PostWeaponEvent( WeaponEvents.Attack );
		if ( Application.IsDedicatedServer ) return;
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( sequence );
		if ( recoil != 0 && !IsProxy && Owner.IsValid() )
			MeleeViewPunch.Apply( Scene.Camera, new Angles( recoil, 0, 0 ) );

		var stock = Sandbox.Mounting.Directory.Get( "hl1" ) as HalfLifeMount;
		var volume = worldHit ? PlayMeleeSurfaceImpact( ContentMount, (char)material, position, stock ) : 1;
		if ( volume > 0 ) PlaySample( $"weapons/{sample}.wav", volume );

		if ( !worldHit ) return;
		_decalPoint = position;
		_decalNormal = normal;
		_decalDelay = decalDelay;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _decalDelay is not { } pending || pending > 0 ) return;
		_decalDelay = null;
		ImpactDecal.Place( _decalPoint, _decalNormal, $"shot{Game.Random.Int( 1, 5 )}", 10 );
	}

	protected override void OnHolstered()
	{
		_retry = _decalDelay = null;
		base.OnHolstered();
	}
}
