using System;
using Sandbox.Npcs;

namespace Source1.Tf2;

/// <summary>
/// The Sydney Sleeper: charges 25% faster, and a scoped hit soaks the victim in Jarate for 2 to 5 seconds by charge. It
/// has no headshots: a scoped headshot is a mini-crit instead, and takes a second off the Sniper's Jarate recharge.
/// Values are the TF2 wiki's.
/// </summary>
[Title( "Sydney Sleeper" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2SydneySleeper : Tf2SniperRifle
{
	const string Model = "models/workshop/weapons/c_models/c_sydney_sleeper/c_sydney_sleeper.mdl";
	public const float MinSoak = 2, MaxSoak = 5;

	protected override float ChargeRateScale => 1.25f;
	protected override Tf2Crit HeadshotCrit => Tf2Crit.Mini;
	protected override string ShotSound => "Weapon_SydneySleeper.Single";

	[Entities.Definitions]
	public static new IEnumerable<EntityDefinition> Definitions() => Rifle<Tf2SydneySleeper>( "sydney_sleeper", "Sydney Sleeper", Model );

	protected override void OnCharacterHit( GameObject victim, bool scoped, float charge, bool headshot, bool killed )
	{
		if ( !scoped || killed ) return;
		Soak( victim, float.Lerp( MinSoak, MaxSoak, charge ) );
		if ( headshot && Owner?.GetComponent<BaseInventoryComponent>()?.Items.OfType<Tf2Jar>().FirstOrDefault() is { } jar )
			jar.Meter = MathF.Min( 1, jar.Meter + 1 / Tf2Jar.Recharge );
	}

	[Rpc.Host]
	void Soak( GameObject victim, float seconds )
	{
		if ( victim.IsValid() && Owner.IsValid() ) Tf2Status.Add( victim, Tf2Cond.Jarated, seconds, Owner.GameObject, this );
	}
}

/// <summary>
/// The Bazaar Bargain: charges half as fast, but each scoped headshot kill adds a head and 25% charge rate, up to six
/// heads and twice the stock rate. Dying loses them all. Values are the TF2 wiki's.
/// </summary>
[Title( "Bazaar Bargain" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2BazaarBargain : Tf2SniperRifle
{
	const string Model = "models/workshop/weapons/c_models/c_bazaar_sniper/c_bazaar_sniper.mdl";
	public const int MaxHeads = 6;

	[Sync] public int Heads { get; set; }

	protected override float ChargeRateScale => 0.5f + 0.25f * Heads;
	protected override string ShotSound => "Weapon_Bazaar_Bargain.Single";

	[Entities.Definitions]
	public static new IEnumerable<EntityDefinition> Definitions() => Rifle<Tf2BazaarBargain>( "bazaar_bargain", "Bazaar Bargain", Model );

	protected override void OnCharacterHit( GameObject victim, bool scoped, float charge, bool headshot, bool killed )
	{
		if ( scoped && headshot && killed ) Heads = Math.Min( MaxHeads, Heads + 1 );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !IsProxy && Heads > 0 && Owner.IsValid() && Npcs.HealthOf( Owner.GameObject ) is { Health: <= 0 } ) Heads = 0;
	}

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		base.DrawHud( painter, crosshair );
		if ( !HasOwner || Owner.IsProxy ) return;
		Tf2Hud.CounterPanel( painter, crosshair * 2, Tf2Teams.HasTeam( Owner ) && Tf2Teams.IsBlue( Owner ), null, $"{Heads}", row: 1 );
	}
}

/// <summary>
/// The Hitman's Heatmaker: body shots deal 20% less. Kills fill its Focus meter, three for a full one. Reload spends the
/// meter on up to 10 seconds of Focus: the rifle charges 25% faster, stays scoped between shots, and each shot starts
/// a quarter charged. Values are the TF2 wiki's.
/// </summary>
[Title( "Hitman's Heatmaker" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2Heatmaker : Tf2SniperRifle
{
	const string Model = "models/workshop/weapons/c_models/c_pro_rifle/c_pro_rifle.mdl";
	public const float FocusTime = 10, KillFocus = 1 / 3f;

	/// <summary>How full the Focus meter is, 0 to 1.</summary>
	[Sync] public float Focus { get; set; }
	[Sync] public bool Focused { get; set; }

	protected override float BodyShotScale => 0.8f;
	protected override float ChargeRateScale => Focused ? 1.25f : 1;
	protected override bool UnscopesAfterShot => !Focused;
	protected override float ChargeAfterShot => Focused ? 0.25f : 0;

	[Entities.Definitions]
	public static new IEnumerable<EntityDefinition> Definitions() => Rifle<Tf2Heatmaker>( "pro_rifle", "Hitman's Heatmaker", Model );

	/// <summary>Adds to the meter on the Sniper's machine, for a kill the host saw.</summary>
	[Rpc.Owner( NetFlags.HostOnly )]
	internal void AddFocus( float amount ) => Focus = MathF.Min( 1, Focus + amount );

	protected override void OnControl()
	{
		base.OnControl();
		if ( HasOwner && !Focused && Focus > 0 && Input.Pressed( "reload" ) ) Focused = true;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( IsProxy || !Focused ) return;
		Focus = MathF.Max( 0, Focus - Time.Delta / FocusTime );
		if ( Focus <= 0 ) Focused = false;
	}

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		base.DrawHud( painter, crosshair );
		if ( !HasOwner || Owner.IsProxy ) return;
		Tf2Hud.CounterPanel( painter, crosshair * 2, Tf2Teams.HasTeam( Owner ) && Tf2Teams.IsBlue( Owner ), null,
			Focused ? "FOCUS" : Focus >= 1 ? "READY" : "FOCUS", row: 1, fill: Focus );
	}
}

/// <summary>
/// The Classic: fire is held to charge and released to shoot, scoped or not, and the scope stays up between shots.
/// Only a fully charged shot can headshot, and body shots deal 10% less. Letting go in mid-air wastes the shot.
/// Values are the TF2 wiki's.
/// </summary>
[Title( "Classic" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2Classic : Tf2SniperRifle
{
	const string Model = "models/weapons/c_models/c_tfc_sniperrifle/c_tfc_sniperrifle.mdl";

	bool _holding, _releasing;

	protected override float BodyShotScale => 0.9f;
	protected override bool Charging => _holding;
	protected override bool ShotUsesCharge => true;
	protected override bool CanHeadshot( bool full ) => full;
	protected override bool UnscopesAfterShot => false;
	protected override string ShotSound => "Weapon_ClassicSniperRifle.Single";

	public override bool CanPrimaryAttack() => _releasing && base.CanPrimaryAttack();

	[Entities.Definitions]
	public static new IEnumerable<EntityDefinition> Definitions() =>
		Rifle<Tf2Classic>( "tfc_sniperrifle", "Classic", Model, w => w.TracerFrequency = 1 );

	protected override void OnControl()
	{
		base.OnControl();
		if ( !HasOwner ) return;
		var held = Input.Down( "attack1" );
		if ( held && !_holding && NextPrimaryFire <= 0 && HasPrimaryAmmo() && !IsDeploying )
		{
			_holding = true;
			ChargedDamage = MinDamage;
		}
		if ( !_holding || held ) return;
		_holding = false;
		if ( !Owner.IsOnGround )
		{
			ChargedDamage = MinDamage;
			return;
		}
		_releasing = true;
		if ( CanPrimaryAttack() ) PrimaryAttack();
		_releasing = false;
	}
}

/// <summary>
/// The Cleaner's Carbine: the SMG with a 20 round clip, 25% slower fire and no random crits. Every 100 damage it deals
/// fills its CRIKEY meter; the secondary attack spends a full meter on 8 seconds of mini-crits. Values are the TF2 wiki's.
/// </summary>
[Title( "Cleaner's Carbine" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2CleanersCarbine : Tf2Firearm
{
	const string Model = "models/workshop/weapons/c_models/c_pro_smg/c_pro_smg.mdl";
	public const float DamageForFull = 100, BoostTime = 8;

	[Sync] public float Crikey { get; set; }

	protected override string ProfileName => "tf_weapon_smg";
	protected override int Reserve => 75;
	protected override bool RandomCrits => false;
	protected override string ShotSound => "Weapon_SMG.Single";

	public override bool CanSecondaryAttack() => Crikey >= 1 && HasOwner;

	public override void SecondaryAttack()
	{
		Crikey = 0;
		SetNextSecondaryFire( 0.5f );
		Boost();
	}

	[Rpc.Host]
	void Boost()
	{
		if ( Owner.IsValid() ) Tf2Status.Add( Owner.GameObject, Tf2Cond.MiniCritBoosted, BoostTime, Owner.GameObject, this );
	}

	/// <summary>Fills the meter on the Sniper's machine, for damage the host saw.</summary>
	[Rpc.Owner( NetFlags.HostOnly )]
	internal void AddDamage( float amount ) => Crikey = MathF.Min( 1, Crikey + amount / DamageForFull );

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
		TeamWeapons.Pair<Tf2CleanersCarbine>( 1, "pro_smg", "Cleaner's Carbine", Model, "models/weapons/c_models/c_sniper_arms.mdl", w =>
		{
			w.DisplayName = "Cleaner's Carbine";
			w.HoldType = "pistol";
			w.PrimaryAmmoType = Tf2Gun.Ammo( "tf_weapon_smg" );
			w.ClipMaxSize = 20;
			w.ReloadTime = 1.1f;
			w.PrimaryDelay = 0.135f;
			w.PrimaryAutomatic = true;
			w.UsableByNpcs = false;
			w.Ballistics = w.Ballistics with { Damage = 8, Pellets = 1, Range = 8192, Radius = 0, SpreadBase = Spread( 0.025f ), SpreadGrowth = 0 };
		}, Tf2CModel.View( "ACT_SECONDARY_VM_", Model ) );

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		base.DrawHud( painter, crosshair );
		if ( !HasOwner || Owner.IsProxy ) return;
		Tf2Hud.CounterPanel( painter, crosshair * 2, Tf2Teams.HasTeam( Owner ) && Tf2Teams.IsBlue( Owner ), null,
			Crikey >= 1 ? "CRIKEY!" : "CRIKEY", row: 1, fill: Crikey );
	}
}

/// <summary>
/// The Bushwacka: crits whenever it would mini-crit, never crits at random, and its holder takes 20% more damage while
/// it's out. Values are the TF2 wiki's.
/// </summary>
[Title( "Bushwacka" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2Bushwacka : Tf2Melee
{
	const string Model = "models/workshop/weapons/c_models/c_croc_knife/c_croc_knife.mdl";
	public const float Vulnerability = 1.2f;

	[Entities.Definitions]
	public static new IEnumerable<EntityDefinition> Definitions() =>
		Define<Tf2Bushwacka>( "croc_knife", "Bushwacka", Model, "models/weapons/c_models/c_sniper_arms.mdl", "Weapon_Machete", 65, 0.8f,
			configureView: Tf2CModel.View( "ACT_MELEE_VM_", Model ) );

	protected override Tf2Crit RollCrit() => Tf2Damage.Boost( AimIgnoreRoot ) == Tf2Crit.None ? Tf2Crit.None : Tf2Crit.Full;

	/// <summary>Whether <paramref name="character"/> is holding a Bushwacka.</summary>
	public static bool IsHeldBy( GameObject character ) =>
		character?.GetComponent<BaseInventoryComponent>()?.ActiveItem is Tf2Bushwacka;
}

/// <summary>The Shahanshah: 25% more damage below half health, 25% less above it. Values are the TF2 wiki's.</summary>
[Title( "Shahanshah" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2Shahanshah : Tf2Melee
{
	const string Model = "models/workshop/weapons/c_models/c_scimitar/c_scimitar.mdl";

	[Entities.Definitions]
	public static new IEnumerable<EntityDefinition> Definitions() =>
		Define<Tf2Shahanshah>( "scimitar", "Shahanshah", Model, "models/weapons/c_models/c_sniper_arms.mdl", "Weapon_Machete", 65, 0.8f,
			configureView: Tf2CModel.View( "ACT_MELEE_VM_", Model ) );

	protected override float HitDamage( SceneTraceResult tr, ref Tf2Crit crit )
	{
		var damage = base.HitDamage( tr, ref crit );
		if ( Owner.IsValid() && Npcs.HealthOf( Owner.GameObject ) is { } health )
			damage *= health.Health < health.MaxHealth * 0.5f ? 1.25f : 0.75f;
		return damage;
	}
}

/// <summary>
/// The Huntsman. Holding fire draws an arrow, fully drawn after a second; letting go fires it at 1800 to 2600 units a
/// second for 50 to 120 damage, falling less the further it was drawn. A headshot crits. Held drawn more than 5 seconds,
/// the Sniper's arm tires and the arrow flies wide for the least damage. The secondary attack lowers a drawn arrow.
/// Values are the TF2 wiki's.
/// </summary>
[Title( "Huntsman" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2Huntsman : ProjectileWeapon, ITf2ShotSound
{
	string ITf2ShotSound.ShotSoundName => "Weapon_CompoundBow.Single";

	const string Model = "models/weapons/c_models/c_bow/c_bow.mdl";
	public const float MinSpeed = 1800, MaxSpeed = 2600, MinDamage = 50, MaxDamage = 120, DrawTime = 1, TireTime = 5;
	public const float MovementScale = 0.53f;

	/// <summary>Whether an arrow is drawn, for the slower walk while drawing.</summary>
	[Sync] public bool Drawing { get; set; }
	TimeSince _drawnAt;
	bool _releasing, _tired, _reserveGiven;
	float _charge;

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
		TeamWeapons.Pair<Tf2Huntsman>( 0, "compound_bow", "Huntsman", Model, "models/weapons/c_models/c_sniper_arms.mdl", w =>
		{
			w.DisplayName = "Huntsman";
			w.HoldType = "rifle";
			w.PrimaryAmmoType = Tf2Gun.Ammo( "tf_weapon_compound_bow" );
			w.UsesClips = false;
			w.PrimaryDelay = 0.5f;
			w.ProjectileDamage = MinDamage;
			w.ExplosionRadius = 0;
			w.UsableByNpcs = false;
		}, Tf2CModel.View( "ACT_ITEM2_VM_", Model ) );

	public override bool CanPrimaryAttack() => _releasing && base.CanPrimaryAttack() && !Tf2SpyState.BlocksAttack( Owner );
	public override bool CanSecondaryAttack() => false;
	public override void DrawCrosshair( Painter painter, Vector2 center ) => Tf2Hud.Crosshair( this, painter, center, Scene.Camera.ScreenRect.Height );

	/// <summary>Whether the player is walking slower with a drawn Huntsman.</summary>
	public static bool SlowsHolder( PlayerController player ) =>
		player.GetComponent<BaseInventoryComponent>()?.ActiveItem is Tf2Huntsman { Drawing: true };

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		base.OnAdded( inventory );
		if ( Sounds.Sound( "Weapon_CompoundBow.Single", "tf2", false ) is { } sound ) AttackSound = sound;
		if ( _reserveGiven || WasDropped || PrimaryAmmoType is null ) return;
		_reserveGiven = true;
		inventory.GiveAmmo( PrimaryAmmoType, PrimaryAmmoType.MaxReserve );
	}

	protected override void OnControl()
	{
		base.OnControl();
		if ( !HasOwner ) return;
		var held = Input.Down( "attack1" );
		if ( held && !Drawing && NextPrimaryFire <= 0 && HasPrimaryAmmo() && !IsDeploying )
		{
			Drawing = true;
			_tired = false;
			_drawnAt = 0;
			Play( "bw_charge" );
			Sound( "Weapon_CompoundBow.SinglePull" );
		}
		if ( !Drawing ) return;
		if ( Input.Pressed( "attack2" ) )
		{
			Drawing = false;
			Play( "bw_idle" );
			Sound( "Weapon_Bow.PullReverse" );
			return;
		}
		if ( !_tired && _drawnAt > TireTime )
		{
			_tired = true;
			Play( "bw_shake" );
		}
		if ( held ) return;
		Drawing = false;
		SetCharge( _tired ? -1 : Math.Clamp( _drawnAt / DrawTime, 0, 1 ) );
		_releasing = true;
		if ( CanPrimaryAttack() ) PrimaryAttack();
		_releasing = false;
	}

	protected override void OnDisabled()
	{
		Drawing = false;
		base.OnDisabled();
	}

	/// <summary>Tells the host how far the next arrow was drawn; below zero for a tired arm. Sent before the launch.</summary>
	[Rpc.Host]
	void SetCharge( float charge ) => _charge = charge;

	void Play( string sequence )
	{
		if ( WeaponModel is SourceViewModel view ) view.PlaySequence( sequence );
	}

	void Sound( string name )
	{
		if ( Sounds.Sound( name, "tf2" ) is { } sound ) GameObject.PlaySound( sound );
	}

	protected override (Vector3 Origin, Vector3 Velocity) LaunchTransform( Vector3 eye, Vector3 forward, Vector3 inherited, ThrowStyle style )
	{
		var charge = MathF.Max( _charge, 0 );
		// Like the rocket, the arrow leaves from beside the eyes but flies at whatever the crosshair is on.
		var origin = eye + Rotation.LookAt( forward ) * new Vector3( 23.5f, -8, -3 );
		if ( Scene.Trace.Ray( eye, origin ).IgnoreGameObjectHierarchy( AimIgnoreRoot ).WithoutTags( "trigger", "projectile" ).Run().Hit ) origin = eye;
		var target = Scene.Trace.Ray( eye, eye + forward * 4096 ).IgnoreGameObjectHierarchy( AimIgnoreRoot ).WithoutTags( "trigger", "projectile" )
			.UseHitboxes().Run().EndPosition;
		var aim = Rotation.LookAt( target - origin );
		if ( _charge < 0 )
		{
			var angles = aim.Angles();
			angles.pitch += Game.Random.Float( -6, 6 );
			angles.yaw += Game.Random.Float( -6, 6 );
			aim = angles.ToRotation();
		}
		return (origin, aim.Forward * float.Lerp( MinSpeed, MaxSpeed, charge ));
	}

	protected override Projectile SpawnProjectile( GameObject attacker, Vector3 origin, Vector3 velocity, float damage, float radius )
	{
		var charge = MathF.Max( _charge, 0 );
		var arrow = Projectile.Spawn<Tf2Arrow>( attacker, "tf2", origin, velocity, float.Lerp( MinDamage, MaxDamage, charge ), 0,
			"models/weapons/w_models/w_arrow.mdl", null, this );
		arrow.Crit = Tf2Damage.RollCrit( attacker, Tf2WeaponProfile.For( "tf_weapon_compound_bow" ) );
		arrow.GravityScale = float.Lerp( 0.5f, 0.1f, charge );
		_charge = 0;
		return arrow;
	}
}

/// <summary>
/// A Huntsman arrow: a crit on a headshot, otherwise its draw's damage. It sticks where it lands for 10 seconds. Passing
/// through a Pyro's flames sets it alight, and a burning arrow sets its target alight.
/// </summary>
public sealed class Tf2Arrow : Projectile
{
	const float StuckTime = 10, FlameReach = 40;

	[Sync( SyncFlags.FromHost )] public Tf2Crit Crit { get; set; }
	[Sync( SyncFlags.FromHost )] public float GravityScale { get; set; } = 0.5f;
	[Sync( SyncFlags.FromHost ), Change( nameof( OnBurningChanged ) )] public bool Burning { get; set; }
	bool _hit, _stuck;
	TimeSince _stuckAt;
	GameObject _fire;

	protected override float Gravity => GravityScale * 800;
	protected override float Lifetime => 10;
	protected override float TraceRadius => 1;

	protected override bool Simulate()
	{
		if ( _stuck )
		{
			if ( _stuckAt > StuckTime ) GameObject.Destroy();
			return false;
		}
		if ( !Burning && Tf2Flamethrower.FlameNear( Scene, WorldPosition, FlameReach ) ) Burning = true;
		return true;
	}

	void OnBurningChanged( bool previous, bool burning )
	{
		if ( !burning || Application.IsDedicatedServer || _fire.IsValid() ) return;
		_fire = MountedEffects.Attach( "flying_flaming_arrow", GameObject, "tf2" );
	}

	protected override void Hit( SceneTraceResult tr )
	{
		if ( _hit ) return;
		_hit = true;
		var flesh = Tf2Blast.IsCharacter( tr.GameObject );
		if ( Networking.IsHost && !tr.HasTag( "source1_sky" ) && flesh && !Tf2Medigun.IsTeammate( Attacker, tr.GameObject ) )
		{
			var aim = new Ray( tr.StartPosition, Velocity.Normal );
			var crit = Tf2Hits.IsHeadshot( Scene, aim, tr, Attacker ) ? Tf2Crit.Full : Crit;
			Damage = Tf2Damage.Scale( Damage, 0, Tf2WeaponProfile.NoCrits, crit );
			var tags = Tf2Damage.Tags( crit );
			if ( Burning ) tags.Add( "burn" );
			if ( crit == Tf2Crit.Full && Crit != Tf2Crit.Full ) tags.Add( DamageTags.Headshot );
			if ( DamageVictim( tr, tags ) ) Tf2Damage.RecordDamage( Attacker, Damage, crit );
			if ( Burning && Tf2Hits.CharacterOf( tr.GameObject ) is { } victim ) Tf2Conditions.Ignite( victim, Attacker, Weapon, Tf2Conditions.MaxBurn );
			if ( crit != Tf2Crit.None ) Tf2Damage.CritEffect( tr.HitPosition, crit == Tf2Crit.Mini );
		}
		ImpactSound( tr.HitPosition, flesh ? "Weapon_Arrow.ImpactFlesh" : tr.Surface?.ResourceName?.Contains( "metal" ) == true ? "Weapon_Arrow.ImpactMetal"
			: tr.Surface?.ResourceName?.Contains( "wood" ) == true ? "Weapon_Arrow.ImpactWood" : "Weapon_Arrow.ImpactConcrete" );
		if ( flesh || tr.HasTag( "source1_sky" ) || !Networking.IsHost )
		{
			if ( Networking.IsHost ) GameObject.Destroy();
			return;
		}
		// In the world it sticks, its tip a little way into the surface.
		_stuck = true;
		_stuckAt = 0;
		WorldPosition = tr.HitPosition + Velocity.Normal * 6;
		Transform.ClearInterpolation();
		Velocity = Vector3.Zero;
		if ( tr.GameObject.IsValid() && tr.GameObject.GetComponent<Rigidbody>() is { MotionEnabled: true } ) GameObject.SetParent( tr.GameObject, true );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ImpactSound( Vector3 position, string name )
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( name, "tf2" ) is { } impact ) Sound.Play( impact, position );
	}
}

/// <summary>
/// A worn Sniper secondary. It does nothing in the hand: carrying it is what counts, as wearing it does in TF2.
/// </summary>
public abstract class Tf2SniperWearable : Weapon
{
	public override bool CanPrimaryAttack() => false;
	public override bool CanSecondaryAttack() => false;

	internal static IEnumerable<EntityDefinition> Define<T>( string name, string title, string model ) where T : Tf2SniperWearable, new() =>
		TeamWeapons.Pair<T>( 1, name, title, model, "models/weapons/c_models/c_sniper_arms.mdl", w =>
		{
			w.DisplayName = title;
			w.HoldType = "melee";
			w.UsesAmmo = false;
			w.UsableByNpcs = false;
		}, v => { v.ReplaceHands = false; v.FieldOfView = 54; v.ActivityPrefix = "ACT_MELEE_VM_"; } );

	// Worn on the back in TF2, so nothing shows in the hand.
	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( WorldModel.IsValid() && WorldModel.Enabled ) WorldModel.Enabled = false;
	}

	/// <summary>The <typeparamref name="T"/> <paramref name="character"/> carries, if any.</summary>
	public static T WornBy<T>( GameObject character ) where T : Tf2SniperWearable =>
		character?.GetComponent<BaseInventoryComponent>()?.Items.OfType<T>().FirstOrDefault();
}

/// <summary>
/// The Razorback: blocks one backstab, breaking with a crack and leaving the Spy unable to attack for 2 seconds. It
/// grows back after 30 seconds or at a resupply. Its wearer can't be overhealed. Values are the TF2 wiki's.
/// </summary>
[Title( "Razorback" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2Razorback : Tf2SniperWearable
{
	public const float Regrow = 30, SpyStun = 2;

	[Sync( SyncFlags.FromHost )] public float BrokenFor { get; private set; }
	public bool Ready => BrokenFor <= 0;

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() => Define<Tf2Razorback>( "razorback", "Razorback", "models/player/items/sniper/knife_shield.mdl" );

	/// <summary>Breaks the shield on the host and plays its crack for everyone.</summary>
	[Rpc.Host]
	internal void Break()
	{
		if ( !Ready ) return;
		BrokenFor = Regrow;
		BreakSound( WorldPosition );
	}

	/// <summary>Grows the shield back now, as a resupply does.</summary>
	internal void Restore()
	{
		if ( Networking.IsHost ) BrokenFor = 0;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void BreakSound( Vector3 position )
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( "Player.Spy_Shield_Break", "tf2" ) is { } sound ) Sandbox.Sound.Play( sound, position );
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( Networking.IsHost && BrokenFor > 0 ) BrokenFor = MathF.Max( 0, BrokenFor - Time.Delta );
	}
}

/// <summary>Darwin's Danger Shield: its wearer takes half damage from fire and never burns. Values are the TF2 wiki's.</summary>
[Title( "Darwin's Danger Shield" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2DangerShield : Tf2SniperWearable
{
	public const float FireScale = 0.5f;

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() => Define<Tf2DangerShield>( "croc_shield", "Darwin's Danger Shield", "models/workshop/player/items/sniper/croc_shield/croc_shield.mdl" );
}

/// <summary>
/// The Cozy Camper: its wearer regenerates health, from 1 a second just after being hurt up to 4 a second, and takes 20%
/// less knockback while scoped. Values are the TF2 wiki's; the ramp's 10 seconds are tuned by feel.
/// </summary>
[Title( "Cozy Camper" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2CozyCamper : Tf2SniperWearable
{
	public const float MinRegen = 1, MaxRegen = 4, RampTime = 10, ScopedKnockback = 0.8f;
	float _carry;

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() => Define<Tf2CozyCamper>( "commandobackpack", "Cozy Camper", "models/workshop/player/items/sniper/xms_sniper_commandobackpack/xms_sniper_commandobackpack.mdl" );

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost || !HasOwner || Npcs.HealthOf( Owner.GameObject ) is not { Health: > 0 } health ) return;
		if ( health.Health >= health.MaxHealth )
		{
			_carry = 0;
			return;
		}
		var since = Tf2Conditions.SinceDamaged( Owner.GameObject );
		_carry += float.Lerp( MinRegen, MaxRegen, Math.Clamp( since / RampTime, 0, 1 ) ) * Time.Delta;
		if ( _carry < 1 ) return;
		var whole = MathF.Floor( _carry );
		_carry -= whole;
		health.Health = MathF.Min( health.MaxHealth, health.Health + whole );
	}
}

/// <summary>Host-side bookkeeping for the Sniper's unlocks: Heatmaker Focus from kills and the Carbine's CRIKEY from damage.</summary>
public sealed class Tf2SniperRules : GameObjectSystem<Tf2SniperRules>, Component.IDamageable.IEvents
{
	public Tf2SniperRules( Scene scene ) : base( scene ) { }

	void Component.IDamageable.IEvents.OnDamaged( Component.IDamageable.DamageEvent e )
	{
		if ( !Networking.IsHost || e.AcceptedDamage <= 0 || e.DamageInfo?.Attacker?.GetComponentInParent<PlayerController>() is not { } attacker ) return;
		if ( e.Victim.IsValid() && e.Victim.Root == attacker.GameObject.Root ) return;
		var inventory = attacker.GetComponent<BaseInventoryComponent>();
		if ( inventory?.ActiveItem is Tf2CleanersCarbine carbine ) carbine.AddDamage( e.AcceptedDamage );
		if ( Tf2Hits.IsDead( e.Victim ) && inventory?.Items.OfType<Tf2Heatmaker>().FirstOrDefault() is { } heatmaker )
			heatmaker.AddFocus( Tf2Heatmaker.KillFocus );
	}
}
