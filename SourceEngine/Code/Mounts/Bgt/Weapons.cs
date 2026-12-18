namespace Source1.Bgt;

public sealed partial class Mount
{
	internal override System.Func<string, string> WeaponIconLookup( IReadOnlyDictionary<string, SourceFile> files )
	{
		const string path = "scripts/items/ship_items.txt";
		if ( !files.TryGetValue( path, out var file ) ) return null;
		var items = VmtFile.ParseKeyValues( file.ReadText(), path, d => Log.Trace( $"{path}:{d.Line}: {d.Message}" ) )
			.FirstOrDefault( x => x.Name.Equals( "ShipItems", System.StringComparison.OrdinalIgnoreCase ) );
		return name => items?.GetBlock( name )?.Values.GetValueOrDefault( "icon" ) is { Length: > 0 } icon
			? VmtFile.NormalizePath( icon, ".vtf" ) : null;
	}

	internal override SourceModelWeaponData CreateWeaponData( VmtParameters script ) => new WeaponData( script );

	private protected override (string Title, int? Capacity) AmmoDefaults( string ammo ) => ammo.ToUpperInvariant() switch
	{
		"PM_AMMO_PRIMARY" => ("Primary Ammo", 5000),
		"PM_AMMO_SECONDARY" => ("Secondary Ammo", 5000),
		_ => base.AmmoDefaults( ammo )
	};

	private protected override IEnumerable<EntityDefinition> WeaponDefinitions( IEnumerable<SourceModelWeaponData> scripts )
	{
		foreach ( var data in scripts.OfType<WeaponData>() )
		{
			if ( data.WorldModel is null || data.ViewModel is null ) continue;
			var alignment = Rotation.FromYaw( 90 );
			// These guns use local X as up in the contestant poses.
			if ( data.AnimType is "shoot_pistol" or "six_shooter" or "flaregun" or "tazer"
				or "shoot_shotgun" or "scoped" or "assault_rifle" or "flamethrower" or "shoot_rocket" )
				alignment = Rotation.FromRoll( 90 ) * alignment;
			var grip = new Transform( data.ClassName == "weapon_shotgun" ? new Vector3( -4, 1, -2.75f ) : Vector3.Zero, alignment );
			var parts = data.ClassName switch
			{
				"weapon_bare_hands" => Set<BareHands>( WeaponBucket.Melee, "Bare Hands", "none", w =>
				{
					w.UsesAmmo = false;
					w.PrimaryAutomatic = w.SecondaryAutomatic = false;
					w.SecondaryDelay = data.FireDelay;
					w.UsableByNpcs = false;
				} ),
				"weapon_body_armour" => Pills<ArmourPill>( "Untoucha-pill" ),
				"weapon_speed_boost" => Pills<SpeedPill>( "Uncatcha-pill" ),
				"weapon_invisibility" => Pills<InvisibilityPill>( "Invisi-pill" ),
				"weapon_damage_boost" => Pills<DamagePill>( "Incredi-pill" ),
				"weapon_axe" => Swing( "Fire Axe" ),
				"weapon_baseball_bat" => Swing( "Baseball Bat" ),
				"weapon_frying_pan" => Swing( "Frying Pan" ),
				"weapon_katana" => Swing( "Katana" ),
				"weapon_syringe" => Set<Syringe>( WeaponBucket.Melee, "Syringe", "knife", w =>
				{
					w.Damage = data.PlayerDamage ?? 1;
					w.Range = data.StrikeRange;
					w.ContactDelay = data.ContactDelay;
					w.Miss = data.Miss;
					w.Discard = data.Discard;
					w.EmptyBodyGroup = data.EmptyBodyGroup;
				} ),
				"weapon_knife" => Swing( "Knife", "knife" ),
				"weapon_assault_rifle" => Firearm<Firearm>( WeaponBucket.Primary, "Assault Rifle", "rifle", automatic: true ),
				"weapon_dropweapon" => Set<MegaMagnet>( WeaponBucket.Equipment, "Mega-Magnet", "shotgun", w =>
				{
					w.Range = data.StrikeRange;
					w.PrimaryAutomatic = false;
					w.UsableByNpcs = false;
				} ),
				"weapon_flaregun" => Set<FlareGun>( WeaponBucket.Sidearm, "Flare Gun", "pistol", w =>
				{
					w.Kind = Projectile.Kinds.BgtFlare;
					w.ProjectileDamage = data.PlayerDamage ?? 0;
					w.ExplosionRadius = 0;
				} ),
				"weapon_flamethrower" => Set<Flamethrower>( WeaponBucket.Primary, "Flamethrower", "rifle", w =>
				{
					w.PrimaryAutomatic = true;
					w.Kind = Projectile.Kinds.BgtFlame;
					w.ProjectileDamage = data.PlayerDamage ?? 0;
					w.ExplosionRadius = 0;
				} ),
				"weapon_flourbag" => Set<MakeUpKit>( WeaponBucket.Equipment, "Make-Up Kit", "grenade", w =>
				{
					w.UsesAmmo = false;
					w.Radius = data.DamageRadius;
				} ),
				"weapon_molotov" => Set<Molotov>( WeaponBucket.Explosive, "Molotov", "grenade", w =>
				{
					w.UsesAmmo = false;
					w.Damage = data.PlayerDamage ?? 20;
					w.Radius = data.DamageRadius;
				} ),
				"weapon_proximity_mine" => Set<RemoteMineWeapon>( WeaponBucket.Explosive, "Remote Mine", "grenade", w =>
				{
					w.UsesAmmo = false;
					w.Damage = data.PlayerDamage ?? 300;
					w.Radius = data.DamageRadius;
				} ),
				"weapon_roborat" => Set<RoboRatWeapon>( WeaponBucket.Explosive, "Robo-Rat", "grenade", w =>
				{
					w.UsesAmmo = w.PrimaryAutomatic = w.UsableByNpcs = false;
				} ),
				"weapon_sleep_sheep" => Set<LullabySheepWeapon>( WeaponBucket.Explosive, "Lullaby Sheep", "grenade", w =>
				{
					w.UsesAmmo = w.UsableByNpcs = false;
					w.Range = data.StrikeRange;
					w.Radius = data.DamageRadius;
				} ),
				"weapon_sleep_sheep_detonator" => Set<SheepRemote>( WeaponBucket.Equipment, "Lullaby Sheep Remote", "pistol", w => w.UsesAmmo = w.UsableByNpcs = false ),
				"weapon_remote_detonator" => Set<Detonator>( WeaponBucket.Equipment, "Detonator", "pistol", w => w.UsesAmmo = false ),
				"weapon_raygun" => Set<RadGun>( WeaponBucket.Sidearm, "Rad Gun", "pistol", w =>
				{
					w.Ballistics = w.Ballistics with { Damage = data.PlayerDamage ?? 5, Range = data.Range ?? 8096, Force = 0 };
				} ),
				"weapon_revolver" => Firearm<Firearm>( WeaponBucket.Sidearm, "Revolver", "pistol" ),
				"weapon_rifle" => Firearm<SniperRifle>( WeaponBucket.ShotgunOrPrecision, "Sniper Rifle", "rifle" ),
				"weapon_shotgun" => Shotgun(),
				"weapon_rocket_launcher" => Set<RocketLauncher>( WeaponBucket.Explosive, "Rocket Launcher", "rpg", w =>
				{
					w.Kind = Projectile.Kinds.BgtRocket;
					w.ProjectileDamage = data.PlayerDamage ?? w.ProjectileDamage;
					w.ExplosionRadius = data.DamageRadius;
				} ),
				"weapon_tazer" => Set<Tazer>( WeaponBucket.Sidearm, "Stun Gun", "pistol", w =>
				{
					w.PrimaryAutomatic = false;
					w.Ballistics = w.Ballistics with { Damage = data.PlayerDamage ?? 0, Range = data.StrikeRange, Force = 0 };
				} ),
				"weapon_gluegun" => Set<GlueGun>( WeaponBucket.Sidearm, "Glue Gun", "pistol", w =>
				{
					w.Kind = Projectile.Kinds.BgtGlue;
					w.ProjectileDamage = data.PlayerDamage ?? 1;
				} ),
				"weapon_tranquilizer" => Set<Tranquilizer>( WeaponBucket.Sidearm, "Dart Gun", "pistol", w =>
				{
					w.Kind = Projectile.Kinds.BgtDart;
					w.ProjectileDamage = data.PlayerDamage ?? 0;
					w.ExplosionRadius = 0;
				} ),
				"weapon_crossbow" => Set<Crossbow>( WeaponBucket.ShotgunOrPrecision, "Crossbow", "rifle", w =>
				{
					w.Kind = Projectile.Kinds.BgtBolt;
					w.ProjectileDamage = data.PlayerDamage ?? w.ProjectileDamage;
					w.ExplosionRadius = 0;
				} ),
				_ => []
			};
			foreach ( var part in parts ) yield return part;

			IEnumerable<EntityDefinition> Swing( string title, string hold = WeaponHolds.MeleeTwoHanded ) =>
				Set<Melee>( WeaponBucket.Melee, title, hold, w =>
				{
					w.ContactDelay = data.ContactDelay;
					w.ChargeIntro = data.ChargeIntro;
					w.ChargedContactDelay = data.ChargedContactDelay;
					w.StunChance = data.StunChance;
					w.ChargeLoop = data.ChargeLoop;
					w.ChargeRelease = data.ChargeRelease;
					w.Range = data.StrikeRange;
					w.Damage = data.PlayerDamage ?? w.Damage;
				} );

			IEnumerable<EntityDefinition> Shotgun()
			{
				// Primary fire always uses the heavy blast. The script's single_shot is silent.
				if ( data.Sounds.TryGetValue( "special1", out var blast ) ) data.Sounds["single_shot"] = blast;
				return Firearm<Bgt.Shotgun>( WeaponBucket.ShotgunOrPrecision, "Shotgun", "shotgun", pelletScale: 2, spreadScale: 1.5f, punchScale: 2 );
			}

			IEnumerable<EntityDefinition> Pills<T>( string title ) where T : Pill, new() =>
				Set<T>( WeaponBucket.Equipment, title, "pistol", w =>
				{
					w.UsesAmmo = false;
					w.PrimaryAutomatic = w.SecondaryAutomatic = false;
					w.UsableByNpcs = false;
				} );

			IEnumerable<EntityDefinition> Firearm<T>( WeaponBucket bucket, string title, string hold, bool automatic = false, int pelletScale = 1, float spreadScale = 1, float punchScale = 1 ) where T : Firearm, new() =>
				Set<T>( bucket, title, hold, w =>
				{
					w.PrimaryAutomatic = automatic;
					w.PunchPitch *= punchScale;
					w.Ballistics = w.Ballistics with { Pellets = data.Pellets * pelletScale, SpreadBase = BulletWeapon.SpreadDegrees( data.Spread * spreadScale ), SpreadGrowth = 0, Radius = 0 };
				} );

			// BGT's held models point along -Y. The sandbox hold socket points along +X.
			IEnumerable<EntityDefinition> Set<T>( WeaponBucket bucket, string title, string hold, System.Action<T> configure ) where T : Weapon, new() =>
				EntityPrefab.WeaponSet<T>( Ident, bucket, data.ClassName["weapon_".Length..], title, data.WorldModel, data.ViewModel, w =>
				{
					if ( data.Sounds.ContainsKey( WeaponEvents.Deploy ) || data.Sounds.ContainsKey( WeaponEvents.Holster ) )
						w.GameObject.AddComponent<EquipmentSounds>();
					w.DisplayName = title;
					w.MuzzleFlashParticle = data.MuzzleFlash;
					w.HoldType = hold;
					w.PrimaryDelay = data.FireDelay;
					w.DeployTime = data.DeployDelay;
					w.HolsterSequence = data.HolsterSequence;
					w.RecoilPitch = w.RecoilYaw = w.PunchRoll = Vector2.Zero;
					w.PunchResponse = Weapon.PunchResponses.AddAngle;
					w.PunchPitch = new( -data.PunchAngle, -data.PunchAngle * 0.5f );
					configure( w );
				}, data.ConfigureView, worldGrip: grip );
		}
	}

	internal static void DrawCrosshair( Weapon weapon, Painter painter, Vector2 center, string role = null )
	{
		if ( weapon.Setup.Data is WeaponData data ) data.DrawCrosshair( painter, center, role );
	}

	sealed class WeaponData : SourceModelWeaponData
	{
		readonly VmtParameters script;
		readonly Dictionary<string, Texture> _textures = new();
		readonly Dictionary<string, SourceHudTexture> _lockSprites = new();

		internal override void ReadCrosshairs( VmtNode root )
		{
			base.ReadCrosshairs( root );
			if ( ClassName != "weapon_rocket_launcher" ) return;
			foreach ( var role in new[] { "lock_on_possible", "locking_on", "locked_on" } )
				if ( SourceHudTexture.Read( root, role ) is { } sprite ) _lockSprites[role] = sprite;
		}

		internal void DrawCrosshair( Painter painter, Vector2 center, string role )
		{
			var region = role is null ? CrosshairTexture : _lockSprites.GetValueOrDefault( role );
			if ( region is not { File: { } material, Width: > 0, Height: > 0 } sprite ) return;
			if ( !_textures.TryGetValue( material, out var texture ) )
				_textures[material] = texture = MountedEffects.SpriteTexture( material, "bgt" );
			if ( !texture.IsValid() ) return;
			var size = new Vector2( sprite.Width, sprite.Height );
			var corner = center - size * 0.5f;
			using var scope = painter.Scope();
			painter.Clip( new Rect( corner, size ) );
			painter.Texture( texture, new Rect( corner - new Vector2( sprite.X, sprite.Y ), new Vector2( texture.Width, texture.Height ) ) );
		}

		internal override ShellEjection ShotBrass { get; }

		internal WeaponData( VmtParameters script )
		{
			this.script = script;
			if ( script.Integer( "clip_size", -1 ) > 0 ) PrimaryAmmo = "PM_AMMO_PRIMARY";
			var type = script.String( "BreachEffect" ) switch
			{
				"ShellEject" => 0,
				"RifleShellEject" => 1,
				"ShotgunShellEject" => 2,
				_ => -1
			};
			if ( type >= 0 && script.String( "viewmodel_attach_breach" ) is not null )
				ShotBrass = new( WeaponEffects.ShellModel( type ), "breach" );
		}
		internal string MuzzleFlash => script.String( "MuzzleFlashParticleEffect" );
		internal string AnimType => script.String( "AnimType" );
		internal float Spread => script.Float( "Spread" );
		internal float PunchAngle => script.Float( "PunchAngle" );
		internal float DeployDelay => script.Float( "PostDeployFireDelay" );
		internal string HolsterSequence => script.String( "viewmodel_act_holster" );
		internal float FireDelay => script.Float( "TimeFireDelay" );
		internal float DamageRadius => script.Float( "DamageRadius" );
		internal string Miss => script.String( "viewmodel_act_miss" );
		internal string Discard => script.String( "viewmodel_act_discard" );
		internal int EmptyBodyGroup => script.Integer( "viewmodelaltbodygroup" );
		internal string ChargeIntro => script.String( "viewmodel_act_hit_centre_intro" );
		internal string ChargeLoop => script.String( "viewmodel_act_hit_centre_loop" );
		internal string ChargeRelease => script.String( "viewmodel_act_hit_centre_outro" );
		internal float ContactDelay => script.Float( "SmackDelay", 0.2f );
		internal float ChargedContactDelay => script.Float( "SmackDelay2", 0.2f );
		internal int StunChance => script.Integer( "StunChance" );
		internal float StrikeRange => script.Float( "Range" );
		internal int Pellets => script.Integer( "BulletsPerShot", 1 );

		internal void ConfigureView( SourceViewModel view )
		{
			view.ReplaceHands = false;
			// The shared rig has a handheld camera bone parented to the right wrist.
			view.CameraBone = null;
			view.WeaponBodyGroup = script.Integer( "viewmodelbodygroup" );
			view.MuzzleAttachment = script.String( "viewmodel_attach_muzzle" );
			view.ShellAttachment = script.String( "viewmodel_attach_breach" );
			view.Idle = script.String( "viewmodel_act_idle" );
			view.EmptyIdle = script.String( "viewmodel_act_idle_lowered" );
			view.Draw = script.String( "viewmodel_act_draw" );
			view.Fire = script.String( "viewmodel_act_primary_attack" );
			view.SecondaryFire = script.String( "viewmodel_act_secondary_attack" );
			view.DryFire = script.String( "viewmodel_act_dryfire" );
			view.Reload = script.String( "viewmodel_act_reload" );
		}
	}
}
