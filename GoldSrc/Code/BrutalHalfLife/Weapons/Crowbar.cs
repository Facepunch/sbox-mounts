using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "Crowbar" ), Category( "Brutal Half-Life" )]
[WeaponPickup( "crowbar", null, 0, WeaponBucket.Melee, 0, PickupModel = "w_weapon", SelectionBucket = 0, Weight = 0, Mount = "bhl" )]
public sealed partial class Crowbar : CrowbarWeapon
{
	const float HeavyWindup = 0.5f;

	[Sync( SyncFlags.FromHost )] public bool FirstDraw { get; internal set; }
	TimeSince? _charging;
	TimeUntil? _retry;
	TimeUntil _fullDamageAt;
	bool _hasDrawn;
	int _swingIndex;
	string _draw = "CROWBAR_DEPLOY1";

	bool Submerged => Owner.IsValid() && WaterBody.Find( Scene, Owner.EyePosition ).IsValid();
	StudioWeaponView View => ViewModel?.GetComponent<StudioWeaponView>();
	internal override string DeploySequence => _draw;
	internal override (string Name, float? Delay) IdleAnimation =>
		($"CROWBAR_IDLE{Game.Random.Int( 1, 3 )}", Game.Random.Float( 10, 15 ));

	internal override void Configure()
	{
		HoldType = WeaponHolds.Melee;
		UsesAmmo = UsesClips = false;
		PrimaryDelay = 0.4f;
		SecondaryDelay = HeavyWindup;
		AttackDamageTags = ["club"];
		Ballistics = new() { Damage = 10, Range = 32, Radius = 0 };
	}

	internal override void PosePickup( SkinnedModelRenderer renderer ) => renderer.SetBodyGroup( "weapon", 5 );

	protected override void CreateViewModel()
	{
		base.CreateViewModel();
		ShowAttachedGib();
	}

	protected override void OnEquipped()
	{
		var first = FirstDraw && !_hasDrawn;
		_draw = first ? "CROWBAR_FIRST_DEPLOY" : $"CROWBAR_DEPLOY{Game.Random.Int( 1, 3 )}";
		DeployTime = first ? 135f / 60f : 36f / 60f;
		_hasDrawn = true;
		base.OnEquipped();
	}

	protected override void OnHolstered()
	{
		_charging = null;
		_retry = null;
		base.OnHolstered();
	}

	public override bool CanPrimaryAttack() => _charging is null && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => _charging is null && base.CanSecondaryAttack();

	public override void PrimaryAttack()
	{
		_swingIndex = _swingIndex % 3 + 1;
		Swing( false, false );
	}

	public override void SecondaryAttack()
	{
		if ( _charging is not null ) return;
		_retry = null;
		_charging = 0;
		View?.Play( Submerged ? "CROWBAR_ATTACKBIGWIND_UW" : "CROWBAR_ATTACKBIGWIND", holdLastFrame: true );
	}

	protected override void Think()
	{
		base.Think();
		if ( _charging is { } elapsed && elapsed >= HeavyWindup && !Input.Down( "attack2" ) )
		{
			_charging = null;
			Swing( true, false );
		}

		if ( _retry is not { } due || due > 0 ) return;
		_retry = null;
		Swing( false, true );
	}

	void Swing( bool heavy, bool retry )
	{
		var underwater = Submerged;
		var ray = AimRay;
		var reach = heavy ? 67 : Ballistics.Range;
		var hit = TraceMelee( ray, reach, out var usedHull );
		var gib = FindGib( ray, reach, hit, usedHull );
		var hitGib = gib.IsValid();
		var contact = hitGib ? gib.WorldPosition : hit.EndPosition;
		var didHit = hit.Hit || hitGib;
		if ( retry && !didHit ) return;

		if ( hitGib || AttachedGib != 0 ) ResolveGibSwing( heavy );

		if ( !hitGib && hit.Hit )
		{
			var damage = Ballistics.Damage;
			if ( heavy && (hit.GameObject?.GetComponentInParent<Maps.BreakableBrush>() is not null ||
				hit.GameObject?.GetComponentInParent<Npc>() is AutomatedTurret) )
				damage *= 3;
			else if ( !heavy && _fullDamageAt > 0 )
				damage *= 0.5f;

			ShootBullet( hit, damage, 0, hitboxTags: false );
		}
		else if ( !didHit && heavy && Owner is { } player && player.Body.IsValid() )
		{
			player.Body.Velocity += ray.Forward * 80;
		}

		var delay = heavy ? 0.35f : didHit ? (underwater ? 0.3f : 0.25f) : (underwater ? 0.6f : PrimaryDelay);
		SetNextFire( delay );
		_fullDamageAt = delay + 1;
		if ( !heavy && !retry && !didHit ) _retry = 0.1f;

		PresentSwing( [new ShotEffect( contact, didHit, hit.Normal, hit.GameObject, hit.Surface )],
			_swingIndex, heavy, underwater, retry, hitGib );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void PresentSwing( ShotEffect[] impact, int swing, bool heavy, bool underwater, bool retry, bool hitGib )
	{
		PostWeaponEvent( WeaponEvents.Attack );
		if ( Application.IsDedicatedServer || impact.Length != 1 ) return;
		var hit = impact[0];
		var outcome = hit.Hit ? "HIT" : "MISS";
		var attack = heavy ? "BIG" : swing.ToString();
		View?.Play( $"CROWBAR_ATTACK{attack}{outcome}{(underwater ? "_UW" : "")}", idleAfter: heavy && !hit.Hit ? 1.8f : 1f );

		if ( !retry )
		{
			var pitch = underwater ? Game.Random.Int( 76, 90 ) : Game.Random.Int( 98, 109 );
			PlaySample( "weapons/cbar_miss1.wav", underwater ? 0.85f : 0.65f, pitch / 100f );
		}
		if ( !hit.Hit ) return;

		if ( hitGib || HitFlesh( hit ) || hit.HitObject?.GetComponentInParent<CorpseDamage>() is not null )
		{
			PlaySample( $"weapons/cbar_hitbod{Game.Random.Int( 1, 3 )}.wav" );
			return;
		}

		PlaySample( heavy ? "weapons/cbar_hit_heavy.wav" : $"weapons/cbar_hit{Game.Random.Int( 1, 2 )}.wav" );
		_ = PlaceDecal( hit.HitPosition, hit.Normal );
	}

	async System.Threading.Tasks.Task PlaceDecal( Vector3 point, Vector3 normal )
	{
		await Task.DelaySeconds( 0.17f );
		if ( IsValid ) ImpactDecal.Place( point, normal, $"shot{Game.Random.Int( 1, 5 )}", 10, ContentMount );
	}
}
