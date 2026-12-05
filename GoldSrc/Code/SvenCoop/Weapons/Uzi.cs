using GoldSrc.HalfLife;

namespace GoldSrc.SvenCoop;

[Title( "Uzi" ), Category( "Sven Co-op" )]
[WeaponPickup( "uzi", "9mm", 250, WeaponBucket.Primary, 5, SelectionBucket = 1, Weight = 15, Mount = "svencoop" )]
public class Uzi : BulletWeapon
{
	const int MagazineSize = 32;

	[Property, Hide, Sync( SyncFlags.FromHost )] public bool HasPair { get; set; }
	[Property, Hide, Sync( SyncFlags.FromHost )]
	public bool UsingPair
	{
		get;
		set
		{
			field = value;
			SecondaryClipSize = value ? MagazineSize : -1;
			ReloadTime = value ? 1.8f : 2.5f;
		}
	}

	string _shotSequence = "shoot";
	bool _wasUsingPair;

	internal virtual bool StartsPaired => false;
	internal override Vector2 PelletSpread => Vector2.One * (UsingPair
		? Spread( 0.06105f, 0.06976f, 0.08716f )
		: Spread( 0.02618f, 0.03490f, 0.05234f ));
	internal override int PlayerMuzzleFlash => 40;
	internal override float IdleAfterReloadStart => ReloadTime;
	internal override string WorldModelPath => UsingPair ? "models/p_2uzis.mdl" : base.WorldModelPath;
	internal override string DeploySequence => UsingPair ? "akimbo_draw" : base.DeploySequence;
	internal override string ShotSequence => _shotSequence;
	internal override string ReloadSequence => !UsingPair ? "reload"
		: Clip1 >= MagazineSize ? "reload_left"
		: Clip2 >= MagazineSize ? "reload_right" : "reload_both";
	internal override (string Name, float? Delay) IdleAnimation => UsingPair
		? ("akimbo_idle", null)
		: ($"idle{Game.Random.Int( 1, 3 )}", null);

	float Spread( float crouching, float standing, float moving ) => Owner switch
	{
		{ } player when player.Velocity.LengthSquared > 0 => moving,
		{ IsDucking: true } => crouching,
		_ => standing
	};

	internal override void Configure()
	{
		HoldType = WeaponHolds.Pistol;
		Handedness = WeaponHandedness.Right;
		PrimaryDelay = 0.07f;
		ClipMaxSize = MagazineSize;
		HasPair = UsingPair = StartsPaired;
		AttackDamageTags = ["bullet"];
		Ballistics = new() { Damage = 10, Range = 8192, Radius = 0 };
	}

	internal override void BindAmmoTypes()
	{
		base.BindAmmoTypes();
		SecondaryAmmoType = PrimaryAmmoType;
	}

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		if ( StartsPaired && Clip1 < 0 ) HasPair = UsingPair = true;
		var existing = inventory.Items.OfType<Uzi>().FirstOrDefault( weapon => weapon != this );
		if ( !existing.IsValid() ) return base.OnAdding( inventory );
		if ( Slot >= 0 ) return false;

		var rounds = Clip1 < 0 ? MagazineSize : Clip1;
		if ( HasPair ) rounds += Clip2 < 0 ? MagazineSize : Clip2;
		if ( existing.HasPair )
		{
			if ( inventory.GiveAmmo( PrimaryAmmoType, rounds ) == 0 ) return false;
		}
		else
		{
			var leftRounds = System.Math.Min( MagazineSize, rounds );
			existing.HasPair = true;
			existing.Clip2 = leftRounds;
			existing.UsingPair = true;
			if ( rounds > leftRounds ) inventory.GiveAmmo( PrimaryAmmoType, rounds - leftRounds );
			if ( existing.IsActive ) existing.ShowModeChange( true );
		}

		GetComponent<GoldSrc.Maps.Relay>()?.Trigger( inventory.GameObject );
		GameObject.Destroy();
		return false;
	}

	protected override bool OnDrop()
	{
		if ( !HasPair || !Owner.IsValid() ) return base.OnDrop();
		var eye = Owner.EyeTransform;
		var spare = WeaponPickupLoader.SpawnDrop<Uzi>( new Transform( eye.Position + eye.Forward * 48, eye.Rotation ) );
		if ( !spare.IsValid() ) return false;

		spare.Clip1 = Clip2;
		if ( spare.GetComponent<Rigidbody>() is { } body )
			body.Velocity = Owner.Velocity + eye.Forward * 200f + Vector3.Up * 100f;
		Clip2 = -1;
		HasPair = UsingPair = false;
		return false; // The inventory keeps the right-hand gun equipped.
	}

	public override Ray AimRay => Owner.IsValid() ? Owner.EyeTransform.ForwardRay : base.AimRay;
	public override bool HasPrimaryAmmo() => base.HasPrimaryAmmo() || (UsingPair && Clip2 > 0);
	public override bool HasSecondaryAmmo() => HasPair;
	protected override bool WantsSecondaryAttack() => HasPair && base.WantsSecondaryAttack();

	public override void SecondaryAttack()
	{
		if ( HasPair ) TogglePair();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void TogglePair()
	{
		if ( !HasPair || !IsActive || IsReloading ) return;
		UsingPair = !UsingPair;
		ShowModeChange( UsingPair );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowModeChange( bool paired )
	{
		if ( IsProxy ) return;
		var duration = paired ? 1.8f : 0.9f;
		SetNextFire( duration );
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( paired ? "akimbo_pull" : "draw_6", idleAfter: duration );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		var name = HasPair ? "Dual Uzis" : "Uzi";
		if ( DisplayName != name )
		{
			DisplayName = name;
			var icon = HasPair ? "weapon_uziakimbo" : "weapon_uzi";
			DisplayIcon = Texture.Load( $"mount://svencoop/icons/{icon}.vtex" );
		}
		if ( !IsActive || _wasUsingPair == UsingPair ) return;
		_wasUsingPair = UsingPair;
		CreateWorldModel();
	}

	public override void PrimaryAttack()
	{
		if ( Owner.IsValid() && WaterBody.Find( Scene, Owner.EyePosition ).IsValid() )
		{
			SetNextPrimaryFire( 0.15f );
			return;
		}

		var right = !IsHeld || TakePrimaryAmmo();
		var left = IsHeld && UsingPair && TakeSecondaryAmmo();
		if ( !right && !left ) return;
		_shotSequence = !UsingPair ? "shoot" : left ? (right ? "shoot_15" : "shoot_13") : "shoot_14";
		var config = Ballistics;
		var pellets = ShootBullets( right && left ? 2 : 1, Vector2.Zero, config.Range, config.Radius, config.Damage, config.Force );
		var effects = new ShotEffect[pellets.Length];
		for ( int i = 0; i < pellets.Length; i++ )
		{
			var hit = pellets[i];
			effects[i] = new( hit.EndPosition, hit.Hit, hit.Normal, hit.GameObject, hit.Surface, NoEvents: i != 0 );
		}

		TimeSinceShoot = 0;
		ShootEffects( effects );
		ReportShot( right, left );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void ReportShot( bool right, bool left )
	{
		PlaySample( right && left ? "weapons/uzi/fire_both" : "weapons/uzi/shoot" );
		if ( right ) EjectShells( 1, false );
		if ( left ) EjectShells( 1, false, localOffset: new( 20, 4, -12 ) );
	}
}

[Title( "Dual Uzis" ), Category( "Sven Co-op" )]
[WeaponPickup( "uzi", "9mm", 250, WeaponBucket.Primary, 6, EntityName = "weapon_uziakimbo", PickupModel = "w_2uzis",
	SelectionBucket = 1, Weight = 20, Mount = "svencoop" )]
public sealed class AkimboUzi : Uzi
{
	internal override bool StartsPaired => true;
}
