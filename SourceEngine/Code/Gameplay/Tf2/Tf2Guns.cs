using System;

namespace Source1.Tf2;

/// <summary>
/// A stock TF2 hitscan gun set up from its TF2 weapon script: the Scattergun, the Scout's Pistol, the Pyro's and Heavy's
/// Shotguns, the SMG and the Revolver. Damage, distance ramp-up and falloff, and crits come from <see cref="Tf2Firearm"/>.
/// </summary>
[Title( "TF2 Gun" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2Gun : Tf2Firearm
{
	/// <summary>The TF2 weapon class for the crit and distance profile, such as tf_weapon_scattergun.</summary>
	[Property] public string WeaponClass { get; set; }
	/// <summary>Spare rounds a fresh class spawns with.</summary>
	[Property] public int SpareAmmo { get; set; }
	/// <summary>The shot's sound script, such as Weapon_Scatter_Gun.Single.</summary>
	[Property] public string FireSound { get; set; }

	protected override string ProfileName => WeaponClass;
	protected override int Reserve => SpareAmmo;
	protected override string ShotSound => FireSound;

	/// <summary>
	/// The spare ammo of one TF2 weapon script, such as tf_weapon_scattergun: each weapon carries its own, as in TF2. The
	/// class shotguns have no pool of their own in the mount, so they share the Engineer shotgun's 32 shells.
	/// </summary>
	internal static BaseAmmoResource Ammo( string script ) =>
		GameResource.Load<BaseAmmoResource>( $"mount://tf2/scripts/ammo/{script}.ammo" )
		?? (script.StartsWith( "tf_weapon_shotgun", StringComparison.Ordinal ) ? GameResource.Load<BaseAmmoResource>( "mount://tf2/scripts/ammo/tf_weapon_shotgun_primary.ammo" ) : null)
		?? GameResource.Load<BaseAmmoResource>( "mount://tf2/scripts/ammo/tf_ammo_primary.ammo" );

	static IEnumerable<EntityDefinition> Define( int slot, string name, string title, string world, string view, string weaponClass, string sound, string hold,
		int clip, int spare, float damage, int pellets, float spread, float delay, float reload, bool automatic = false ) =>
		TeamWeapons.Pair<Tf2Gun>( slot, name, title, world, view, w =>
		{
			w.DisplayName = title;
			w.HoldType = hold;
			w.WeaponClass = weaponClass;
			w.FireSound = sound;
			w.SpareAmmo = spare;
			w.PrimaryAmmoType = Ammo( $"tf_weapon_{name}" );
			w.ClipMaxSize = clip;
			w.ReloadTime = reload;
			w.PrimaryDelay = delay;
			w.PrimaryAutomatic = automatic;
			w.UsableByNpcs = false;
			w.Ballistics = w.Ballistics with { Damage = damage, Pellets = pellets, Range = 8192, Radius = 0, SpreadBase = Spread( spread ), SpreadGrowth = 0 };
		}, v => { v.ReplaceHands = false; v.FieldOfView = 54; } );

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
	[
		// tf_weapon_scattergun: 10 pellets of 6, 6 shells loaded one at a time, 32 spare.
		.. Define( 0, "scattergun", "Scattergun", "models/weapons/w_models/w_scattergun.mdl", "models/weapons/v_models/v_scattergun_scout.mdl",
			"tf_weapon_scattergun", "Weapon_Scatter_Gun.Single", "shotgun", 6, 32, 6, 10, 0.0675f, 0.625f, 0.5f ),
		// tf_weapon_pistol_scout: the Engineer's pistol with the Scout's arms, 36 spare.
		.. Define( 1, "pistol_scout", "Scout Pistol", "models/weapons/w_models/w_pistol.mdl", "models/weapons/v_models/v_pistol_scout.mdl",
			"tf_weapon_pistol", "Weapon_Pistol.Single", "pistol", 12, 36, 15, 1, 0.04f, 0.15f, 1.005f, automatic: true ),
		.. Define( 1, "shotgun_pyro", "Pyro Shotgun", "models/weapons/w_models/w_shotgun.mdl", "models/weapons/v_models/v_shotgun_pyro.mdl",
			"tf_weapon_shotgun", "Weapon_Shotgun.Single", "shotgun", 6, 32, 6, 10, 0.0675f, 0.625f, 0.5f ),
		.. Define( 1, "shotgun_hwg", "Heavy Shotgun", "models/weapons/w_models/w_shotgun.mdl", "models/weapons/v_models/v_shotgun_heavy.mdl",
			"tf_weapon_shotgun", "Weapon_Shotgun.Single", "shotgun", 6, 32, 6, 10, 0.0675f, 0.625f, 0.5f ),
		// tf_weapon_smg: 8 damage every 0.1s, 25 rounds, 75 spare.
		.. Define( 1, "smg", "SMG", "models/weapons/w_models/w_smg.mdl", "models/weapons/v_models/v_smg_sniper.mdl",
			"tf_weapon_smg", "Weapon_SMG.Single", "pistol", 25, 75, 8, 1, 0.025f, 0.1f, 1.1f, automatic: true ),
		// tf_weapon_revolver: 40 damage every 0.5s, 6 rounds, 24 spare.
		.. Define( 0, "revolver", "Revolver", "models/weapons/w_models/w_revolver.mdl", "models/weapons/v_models/v_revolver_spy.mdl",
			"tf_weapon_revolver", "Weapon_Revolver.Single", "pistol", 6, 24, 40, 1, 0.025f, 0.5f, 1.133f ),
	];
}

/// <summary>
/// The Sniper Rifle. Unscoped it deals 50. Scoped (the secondary attack, 20 degrees) it charges 50
/// damage a second up to 150, a headshot is a crit, and the Sniper slows to 80 units a second. Firing unzooms, and the
/// scope comes back when the bolt is worked 1.5 seconds later, as with TF2's cl_autorezoom.
/// </summary>
[Title( "Sniper Rifle" )]
[Category( "Team Fortress 2" )]
public class Tf2SniperRifle : Tf2Firearm
{
	protected const float ChargePerSecond = 50, MinDamage = 50, MaxDamage = 150, NoHeadshotAfterZoom = 0.2f;
	public const float ZoomedSpeed = 80;

	protected override string ProfileName => "tf_weapon_sniperrifle";
	protected override int Reserve => 25;

	[Sync] public float ChargedDamage { get; set; }

	// What the Sniper's unlocks change.
	/// <summary>Damage multiplier on a fully charged shot (the Machina's +15%).</summary>
	protected virtual float FullChargeScale => 1;
	/// <summary>False for rifles that only fire scoped, as the Machina.</summary>
	protected virtual bool FiresUnscoped => true;
	/// <summary>A fully charged shot goes through every player and NPC on its line, as the Machina's does.</summary>
	protected virtual bool PenetratesWhenCharged => false;
	/// <summary>How fast the shot charges against the stock rifle.</summary>
	protected virtual float ChargeRateScale => 1;
	/// <summary>Damage multiplier on a shot that isn't a headshot.</summary>
	protected virtual float BodyShotScale => 1;
	/// <summary>The crit a headshot deals: a full crit, or a mini-crit for the Sydney Sleeper.</summary>
	protected virtual Tf2Crit HeadshotCrit => Tf2Crit.Full;
	// The unlocks share the Sniper's arms with the SMG, so they name the rifle's shot themselves.
	protected override string ShotSound => "Weapon_SniperRifle.Single";
	/// <summary>Whether the rifle is charging its next shot: while scoped, or while fire is held for the Classic.</summary>
	protected virtual bool Charging => IsZoomed;
	/// <summary>Whether this shot uses the charge: scoped shots, or every shot for the Classic.</summary>
	protected virtual bool ShotUsesCharge => IsZoomed;
	/// <summary>Whether this shot can be a headshot: scoped, once the scope has settled.</summary>
	protected virtual bool CanHeadshot( bool full ) => IsZoomed && _zoomedAt > NoHeadshotAfterZoom;
	/// <summary>Whether a scoped shot drops the scope until the bolt is worked.</summary>
	protected virtual bool UnscopesAfterShot => true;
	/// <summary>The charge a shot leaves behind when the scope stays up.</summary>
	protected virtual float ChargeAfterShot => 0;
	/// <summary>Called on the shooter's machine for each character a shot hits, with how charged it was, 0 to 1.</summary>
	protected virtual void OnCharacterHit( GameObject victim, bool scoped, float charge, bool headshot, bool killed ) { }

	/// <summary>How charged the next shot is, 0 to 1.</summary>
	public float ChargeFraction => Math.Clamp( (ChargedDamage - MinDamage) / (MaxDamage - MinDamage), 0, 1 );

	public override bool CanPrimaryAttack() => base.CanPrimaryAttack() && (FiresUnscoped || IsZoomed);
	TimeSince _zoomedAt;
	bool _rezoom;
	Texture _scope;

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
		TeamWeapons.Pair<Tf2SniperRifle>( 0, "sniperrifle", "Sniper Rifle", "models/weapons/w_models/w_sniperrifle.mdl",
			"models/weapons/v_models/v_sniperrifle_sniper.mdl", w =>
			{
				w.DisplayName = "Sniper Rifle";
				w.HoldType = "rifle";
				w.UsesClips = false;
				w.PrimaryAmmoType = Tf2Gun.Ammo( "tf_weapon_sniperrifle" );
				w.PrimaryDelay = 1.5f;
				w.SecondaryDelay = 0.3f;
				w.Secondary = SecondaryFires.Zoom;
				w.UsableByNpcs = false;
				w.Ballistics = w.Ballistics with { Damage = MinDamage, Pellets = 1, Range = 8192, Radius = 0, SpreadBase = 0, SpreadGrowth = 0 };
			}, v => { v.ReplaceHands = false; v.FieldOfView = 54; } );

	public bool Scoped => IsZoomed;

	/// <summary>One of the Sniper's unlockable rifles on his own arms, RED and BLU.</summary>
	internal static IEnumerable<EntityDefinition> Rifle<T>( string name, string title, string model, Action<T> configure = null ) where T : Tf2SniperRifle, new() =>
		TeamWeapons.Pair<T>( 0, name, title, model, "models/weapons/c_models/c_sniper_arms.mdl", w =>
		{
			w.DisplayName = title;
			w.HoldType = "rifle";
			w.UsesClips = false;
			w.PrimaryAmmoType = Tf2Gun.Ammo( "tf_weapon_sniperrifle" );
			w.PrimaryDelay = 1.5f;
			w.SecondaryDelay = 0.3f;
			w.Secondary = SecondaryFires.Zoom;
			w.UsableByNpcs = false;
			w.Ballistics = w.Ballistics with { Damage = MinDamage, Pellets = 1, Range = 8192, Radius = 0, SpreadBase = 0, SpreadGrowth = 0 };
			configure?.Invoke( w );
		}, Tf2CModel.View( "ACT_PRIMARY_VM_", model ) );

	/// <summary>Whether the player is slowed by a scoped Sniper Rifle.</summary>
	internal static bool SlowsHolder( PlayerController player ) =>
		player.GetComponent<BaseInventoryComponent>()?.ActiveItem is Tf2SniperRifle { Scoped: true };

	protected override void SetZoom( int level )
	{
		var was = IsZoomed;
		base.SetZoom( level );
		if ( IsZoomed && !was ) _zoomedAt = 0;
		if ( !IsZoomed ) ChargedDamage = 0;
		_rezoom = false;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( ViewModel.IsValid() ) ViewModel.Tags.Set( "sniper_scoped", IsZoomed && HasOwner && !Owner.ThirdPerson );
		if ( IsProxy ) return;
		if ( Charging && NextPrimaryFire <= 0 ) ChargedDamage = MathF.Min( ChargedDamage + ChargePerSecond * ChargeRateScale * Time.Delta, MaxDamage );
		// Rezoom once the bolt is worked, if the player is still holding the rifle.
		if ( _rezoom && NextPrimaryFire <= 0 && IsActive )
		{
			_rezoom = false;
			if ( HasPrimaryAmmo() ) SetZoom( 1 );
		}
	}

	protected override void OnDisabled()
	{
		if ( !IsProxy && IsZoomed ) SetZoom( 0 );
		base.OnDisabled();
	}

	protected override SceneTraceResult[] TraceVolley( int count, Vector2 spread )
	{
		var attacker = AimIgnoreRoot;
		var aim = AimRay;
		var scoped = IsZoomed;
		var charged = ShotUsesCharge;
		var full = charged && ChargedDamage >= MaxDamage;
		var charge = charged ? ChargeFraction : 0;
		var canHeadshot = CanHeadshot( full );
		var damage = charged ? MathF.Max( ChargedDamage, MinDamage ) : MinDamage;
		if ( full ) damage *= FullChargeScale;
		var pierce = full && PenetratesWhenCharged;
		var results = new List<SceneTraceResult>();
		var passed = new List<GameObject>();
		var kills = 0;
		// A penetrating shot carries on past each character it hits; any other stops at the first thing.
		for ( var i = 0; i < 8; i++ )
		{
			var trace = BulletTrace( aim, Ballistics.Range, Ballistics.Radius ).UseHitboxes();
			foreach ( var through in passed ) trace = trace.IgnoreGameObjectHierarchy( through );
			var hit = trace.Run();
			results.Add( hit );
			if ( !hit.Hit ) break;
			var headshot = canHeadshot && IsHeadshot( aim, hit, passed );
			var boost = Tf2Damage.Boost( attacker );
			var crit = headshot && HeadshotCrit > boost ? HeadshotCrit : boost;
			var victim = Tf2Hits.CharacterOf( hit.GameObject );
			var dealt = Tf2Damage.Scale( damage * (headshot ? 1 : BodyShotScale), hit.Distance, Tf2WeaponProfile.For( ProfileName ), crit );
			// TF2's headshot is the crit alone: the hitbox's own damage scaling is left out.
			var tags = Tf2Damage.Tags( crit, DamageTags.Bullet );
			if ( headshot ) tags.Add( DamageTags.Headshot );
			ShootBullet( hit, dealt, Ballistics.Force, tags, hitboxTags: false );
			if ( hit.GameObject?.GetComponentInParent<Component.IDamageable>() is not null )
			{
				Tf2Damage.RecordDamage( attacker, dealt, crit );
				if ( headshot ) Tf2Damage.CritEffect( hit.HitPosition, false );
			}
			if ( !victim.IsValid() ) break;
			var killed = Tf2Hits.IsDead( victim );
			if ( killed ) kills++;
			OnCharacterHit( victim, scoped, charge, headshot, killed );
			if ( !pierce ) break;
			passed.Add( victim );
		}
		// The Machina's "double kill" when one shot goes through and kills two or more.
		if ( kills >= 2 ) PenetrationKillSound();
		// TF2 unzooms after a scoped shot and, with cl_autorezoom, zooms back in once the bolt is worked.
		if ( scoped && UnscopesAfterShot )
		{
			SetZoom( 0 );
			_rezoom = true;
		}
		else ChargedDamage = MinDamage + ChargeAfterShot * (MaxDamage - MinDamage);
		return results.ToArray();
	}

	[Rpc.Broadcast]
	void PenetrationKillSound()
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( "Game.PenetrationKill", "tf2" ) is { } sound ) Sound.Play( sound );
	}

	/// <summary>
	/// Whether the shot is on the head hitbox. Bodies also have a physics hull that bullets meet first, so the hitboxes
	/// are traced on their own along the same line.
	/// </summary>
	bool IsHeadshot( Ray aim, SceneTraceResult hit, List<GameObject> passed )
	{
		if ( !hit.Hit || !hit.GameObject.IsValid() ) return false;
		if ( hit.Hitbox is { } box ) return box.Tags?.Has( DamageTags.Headshot ) == true;
		var trace = Scene.Trace.Ray( aim.Position, hit.EndPosition + aim.Forward * 64 ).UseHitboxes().UsePhysicsWorld( false )
			.IgnoreGameObjectHierarchy( AimIgnoreRoot );
		foreach ( var through in passed ) trace = trace.IgnoreGameObjectHierarchy( through );
		var boxes = trace.Run();
		return boxes.Hit && boxes.GameObject?.Root == hit.GameObject.Root && boxes.Hitbox?.Tags?.Has( DamageTags.Headshot ) == true;
	}

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		if ( !IsZoomed ) base.DrawCrosshair( painter, center );
	}

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		if ( IsZoomed && HasOwner && !Owner.ThirdPerson && Scene.Camera.IsValid() ) DrawScope( painter, crosshair * 2 );
		base.DrawHud( painter, crosshair );
	}

	/// <summary>The sniper scope: hud/scope_sniper_ul mirrored into four quadrants, black past it, and the charge meter to the right.</summary>
	void DrawScope( Painter painter, Vector2 size )
	{
		_scope ??= MountedEffects.SpriteTexture( "hud/scope_sniper_ul", "tf2" );
		using var scope = painter.Scope();
		painter.BlendMode = BlendMode.Normal;
		painter.Stroke = Stroke.None;
		painter.Fill = Color.Black;
		// TF2 draws the lens over a 4:3 area centred on the screen, each quarter the same texture mirrored, in black.
		var center = new Vector2( (int)size.x / 2, (int)size.y / 2 );
		var half = new Vector2( size.y * 2 / 3, size.y / 2 );
		var radius = half.y;
		if ( center.x > half.x )
		{
			painter.Rect( new Rect( 0, 0, center.x - half.x + 1, size.y ) );
			painter.Rect( new Rect( center.x + half.x - 1, 0, size.x - center.x - half.x + 1, size.y ) );
		}
		if ( _scope.IsValid() )
		{
			painter.Translate( center );
			for ( var x = -1; x <= 1; x += 2 )
				for ( var y = -1; y <= 1; y += 2 )
				{
					using var quadrant = painter.Scope();
					painter.Scale( x, y );
					painter.Texture( _scope, new Rect( -half.x, -half.y, half.x + 1, half.y + 1 ), Color.Black );
				}
			painter.Translate( -center );
		}
		else painter.Ring( center, radius, size.Length );

		// The charge meter, filling from the bottom as the shot charges.
		var fraction = (ChargedDamage / MaxDamage).Clamp( 0, 1 );
		var meter = new Rect( center.x + radius * 0.55f, center.y - radius * 0.25f, radius * 0.04f, radius * 0.5f );
		painter.Fill = Color.Black.WithAlpha( 0.6f );
		painter.Rect( meter );
		painter.Fill = fraction >= 1 ? new Color( 1f, 0.85f, 0.3f ) : Color.White;
		painter.Rect( new Rect( meter.Left, meter.Bottom - meter.Height * fraction, meter.Width, meter.Height * fraction ) );
	}
}
